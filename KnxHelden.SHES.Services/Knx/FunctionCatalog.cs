#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities.Knx;
using Microsoft.EntityFrameworkCore;
using static KnxHelden.SHES.Knx.KnxSignalRole;

namespace KnxHelden.SHES.Services.Knx;

public sealed record FunctionChoice(Guid Id, string Title, Guid? Parent = null)
{
    public override string ToString() => Title;
}

public sealed class FunctionCatalog(Guid projectId)
{
    public Guid ProjectId => projectId;
    public List<FunctionChoice> Sites { get; } = [];
    public List<FunctionChoice> Locations { get; } = [];
    public List<FunctionChoice> Devices { get; } = [];
    public List<FunctionChoice> Channels { get; } = [];
    public List<FunctionChoice> Addresses { get; } = [];
    public Dictionary<Guid, List<FunctionChoice>> Objects { get; } = [];
    public Dictionary<Guid, KnxDptId> Types { get; } = [];
    private readonly Dictionary<Guid, KnxDptId[]> declared = [];
    private readonly Dictionary<Guid, KnxComObject> objects = [];
    private readonly HashSet<Guid> conflicts = [];
    private readonly List<BuildingFunction> proposed = [];

    public static KnxSignalRole[] Roles(KnxFunctionKind kind) => kind switch
    {
        KnxFunctionKind.Switching => [Switch, SwitchState],
        KnxFunctionKind.Dimming => [Switch, SwitchState, DimRelative, Brightness, BrightnessState],
        KnxFunctionKind.Blinds => [Move, Stop, Position, PositionState, MovementState],
        KnxFunctionKind.Heating => [Setpoint, SetpointState, Temperature],
        _ => []
    };

    public static bool Command(KnxSignalRole role) => role is Switch or DimRelative or Brightness or Move or Stop or Position or Setpoint;

    public static bool Compatible(KnxSignalRole role, KnxDptId code) => role switch
    {
        Switch => code is { Main: 1, Sub: 1 },
        SwitchState => code is { Main: 1, Sub: 1 or 11 },
        DimRelative => code is { Main: 3, Sub: 7 },
        Brightness or BrightnessState or Position or PositionState => code is { Main: 5, Sub: 1 },
        Move => code is { Main: 1, Sub: 8 },
        Stop => code is { Main: 1, Sub: 1 or 9 or 17 },
        MovementState => code is { Main: 1, Sub: 11 },
        Setpoint or SetpointState or Temperature => code is { Main: 9, Sub: 1 },
        _ => false
    };

    internal void Register(KnxInstallation site, Dictionary<Guid, ExplorerItem> index, KnxAnalysis analysis)
    {
        Sites.Add(new(site.Id, site.Name));
        foreach (var a in site.GroupAddresses.OrderBy(a => a.Address.Value))
        {
            Addresses.Add(new(a.Id, index[a.Id].Title, site.Id));
            Objects[a.Id] = [];
            declared[a.Id] = a.DatapointTypes.Select(t => t.Code).ToArray();
        }
        foreach (var p in site.Participants)
        {
            Devices.Add(new(p.Id, index[p.Id].Title, site.Id));
            foreach (var c in p.Channels) Channels.Add(new(c.Id, index[c.Id].Title, p.Id));
            foreach (var o in p.Objects)
            {
                objects[o.Id] = o;
                declared[o.Id] = o.DatapointTypes.Select(t => t.Code).ToArray();
                foreach (var link in o.Associations)
                    Objects[link.GroupAddressId].Add(new(o.Id, index[o.Id].Title, p.Id));
            }
        }
        foreach (var f in analysis.Findings)
        {
            if (f.Kind is KnxFindingKind.IncompatibleSize or KnxFindingKind.IncompatibleTypes or KnxFindingKind.DifferentSubtypes)
                conflicts.Add(Guid.Parse(f.AddressId!));
            if (f.Kind == KnxFindingKind.DuplicateObjectNumber) conflicts.Add(Guid.Parse(f.ObjectId!));
        }
        foreach (var s in analysis.Suggestions)
        {
            var first = s.Signals.First(x => Command(x.Role));
            var function = new BuildingFunction
            {
                ProjectId = projectId, InstallationId = site.Id, Kind = s.Kind.ToString(),
                SuggestionKey = $"{s.DeviceId}/{s.ChannelId ?? first.ObjectId}/{s.Kind}",
                Name = index[Guid.Parse(first.AddressId)].Title,
                Status = FunctionStatus.Suggested
            };
            foreach (var signal in s.Signals)
            {
                var code = new KnxDptId(signal.Type.Main, signal.Type.Sub);
                function.Bindings.Add(new KnxSignalBinding
                {
                    InstallationId = site.Id, FunctionId = function.Id, Role = signal.Role.ToString(),
                    GroupAddressId = Guid.Parse(signal.AddressId), ComObjectId = Guid.Parse(signal.ObjectId),
                    DptId = Types.Single(t => t.Value == code).Key,
                    IsTarget = Command(signal.Role) && s.Signals.Count(x => x.Role == signal.Role) == 1
                });
            }
            proposed.Add(function);
        }
    }

    internal async Task<List<BuildingFunction>> SynchronizeAsync(ShesDbContext db, CancellationToken token)
    {
        var saved = await db.BuildingFunctions.AsNoTracking().Where(f => f.ProjectId == projectId)
            .Include(f => f.Bindings).Include(f => f.Ports).AsSplitQuery().ToListAsync(token);
        var known = saved.Select(f => f.SuggestionKey).ToHashSet();
        var added = proposed.Where(f => known.Add(f.SuggestionKey)).ToList();
        if (added.Count > 0)
        {
            db.BuildingFunctions.AddRange(added);
            await db.SaveChangesAsync(token);
            db.ChangeTracker.Clear();
            saved.AddRange(added);
        }
        return saved;
    }

    public IEnumerable<FunctionChoice> AvailableTypes(Guid address, Guid? obj, KnxSignalRole role)
    {
        if (!Objects.ContainsKey(address)) return [];
        bool Allows(Guid id, KnxDptId code) => declared.TryGetValue(id, out var set) &&
            (set.Length == 0 || set.Any(d => d.Main == code.Main && (d.Sub == null || d.Sub == code.Sub)));
        return Types.Where(t => Compatible(role, t.Value) && Allows(address, t.Value) &&
            (obj == null || Allows(obj.Value, t.Value)) &&
            Objects[address].All(o => Allows(o.Id, t.Value))).Select(t => new FunctionChoice(t.Key, t.Value.ToString()));
    }

    public string? Check(BuildingFunction f, bool approval)
    {
        if (f.ProjectId != projectId || !Sites.Any(s => s.Id == f.InstallationId) ||
            (f.LocationId != null && !Locations.Any(l => l.Id == f.LocationId))) return "Location";
        if (string.IsNullOrWhiteSpace(f.Name) || !Enum.TryParse<KnxFunctionKind>(f.Kind, out var kind) ||
            !Enum.IsDefined(kind) || !Enum.IsDefined(f.Status)) return "Name";
        if (f.Ports.Any(p => !Devices.Any(d => d.Id == p.ParticipantId && d.Parent == f.InstallationId) ||
            (p.ChannelId != null && !Channels.Any(c => c.Id == p.ChannelId && c.Parent == p.ParticipantId)) ||
            string.IsNullOrWhiteSpace(p.Output)) ||
            f.Ports.GroupBy(p => (p.ParticipantId, p.Output.Trim().ToUpperInvariant())).Any(g => g.Count() > 1)) return "Port";
        if (f.Bindings.GroupBy(b => (b.Role, b.GroupAddressId)).Any(g => g.Count() > 1)) return "Duplicate";
        foreach (var group in f.Bindings.GroupBy(b => b.Role))
        {
            if (!Enum.TryParse<KnxSignalRole>(group.Key, out var role) || role.ToString() != group.Key) return "Link";
            var count = group.Count(b => b.IsTarget);
            if (count > 1 || (approval && Command(role) && count != 1)) return "Target";
        }
        foreach (var b in f.Bindings)
        {
            if (!Enum.TryParse<KnxSignalRole>(b.Role, out var role) || !Roles(kind).Contains(role) ||
                !Addresses.Any(a => a.Id == b.GroupAddressId && a.Parent == f.InstallationId) ||
                (b.ComObjectId != null && !Objects[b.GroupAddressId].Any(o => o.Id == b.ComObjectId))) return "Link";
            if (b.IsTarget && !Command(role)) return "Target";
            if (approval && b.DptId != null && !AvailableTypes(b.GroupAddressId, b.ComObjectId, role).Any(t => t.Id == b.DptId)) return "Type";
            if (b.DptId is Guid dpt && !Types.ContainsKey(dpt)) return "Type";
            if (!approval) continue;
            if (b.DptId == null || conflicts.Contains(b.GroupAddressId)) return "Type";
            var bits = Types[b.DptId.Value].Main switch { 1 => 1, 3 => 4, 5 => 8, 9 => 16, _ => 0 };
            if (Objects[b.GroupAddressId].Any(x => objects[x.Id].BitLength is int length && length != bits))
                return "Type";
            var linked = Objects[b.GroupAddressId].Select(x => objects[x.Id]).Where(o =>
                !conflicts.Contains(o.Id) && o.Communication != false).ToList();
            var candidates = linked.Where(o => b.ComObjectId == null || o.Id == b.ComObjectId);
            if (!candidates.Any(o => Command(role) ? o.Write == true :
                o.Transmit == true && o.Associations.Any(a => a.GroupAddressId == b.GroupAddressId && a.IsSending == true)))
                return "Direction";
            if (b.AllowRead && !linked.Any(o => o.Read == true)) return "Read";
        }
        bool Target(KnxSignalRole role) => f.Bindings.Any(b => b.IsTarget && b.Role == role.ToString());
        if (approval && !(kind switch
        {
            KnxFunctionKind.Switching => Target(Switch),
            KnxFunctionKind.Dimming => Target(Brightness) || Target(DimRelative),
            KnxFunctionKind.Blinds => Target(Move),
            KnxFunctionKind.Heating => Target(Setpoint),
            _ => false
        })) return "Required";
        return null;
    }

    public async Task SaveAsync(ShesDbContext db, BuildingFunction draft)
    {
        if (Check(draft, draft.Status == FunctionStatus.Confirmed) is string issue)
            throw new InvalidOperationException(issue);
        await using var tx = await db.Database.BeginTransactionAsync();
        var row = await db.BuildingFunctions.AsTracking().SingleOrDefaultAsync(f => f.Id == draft.Id && f.ProjectId == projectId);
        if (row == null)
        {
            if (draft.SuggestionKey != null) throw new InvalidOperationException();
            row = new BuildingFunction { Id = draft.Id, ProjectId = projectId, InstallationId = draft.InstallationId };
            db.Add(row);
        }
        else
        {
            if (row.InstallationId != draft.InstallationId) throw new InvalidOperationException();
            await db.Set<KnxSignalBinding>().Where(b => b.FunctionId == row.Id).ExecuteDeleteAsync();
            await db.Set<FunctionPort>().Where(p => p.FunctionId == row.Id).ExecuteDeleteAsync();
        }
        row.Name = draft.Name.Trim();
        row.Kind = draft.Kind;
        row.LocationId = draft.LocationId;
        row.Status = draft.Status;
        foreach (var b in draft.Bindings)
            db.Add(new KnxSignalBinding
            {
                FunctionId = row.Id, InstallationId = row.InstallationId, Role = b.Role, DptId = b.DptId,
                GroupAddressId = b.GroupAddressId, ComObjectId = b.ComObjectId, IsTarget = b.IsTarget, AllowRead = b.AllowRead
            });
        foreach (var p in draft.Ports)
            db.Add(new FunctionPort
            {
                FunctionId = row.Id, InstallationId = row.InstallationId, ParticipantId = p.ParticipantId,
                ChannelId = p.ChannelId, Output = p.Output.Trim()
            });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        db.ChangeTracker.Clear();
    }
}
