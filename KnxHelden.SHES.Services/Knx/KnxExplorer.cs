#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Services.Knx;

public enum ExplorerSection { Topology, Devices, Groups, Objects, Findings, Suggestions }

public sealed record ExplorerLink(ExplorerItem Target, string Label)
{
    public string Caption => $"{Label}   ›   {Target.Title}";
}

public sealed class ExplorerItem(ExplorerSection section, string kind, string title, string details)
{
    public BuildingFunction? Function { get; init; }
    public ExplorerSection Section { get; } = section;
    public string Kind { get; } = kind;
    public string Title { get; } = title;
    public string Details { get; } = details;
    public List<ExplorerLink> Links { get; } = [];
    public string Subtitle => string.Join("  ·  ", new[] { Kind, Details.Split('\n')[0] }.Where(x => x.Length > 0));

    internal void Connect(ExplorerItem? target, string? label = null, string? reverse = null)
    {
        if (target == null) return;
        Links.Add(new(target, label ?? target.Kind));
        target.Links.Add(new(this, reverse ?? Kind));
    }
}

public sealed class KnxExplorer(Guid projectId = default)
{
    private readonly Dictionary<Guid, ExplorerItem> index = new();
    public FunctionCatalog Functions { get; } = new(projectId);
    private readonly List<ExplorerItem> items = [];
    public IReadOnlyList<ExplorerItem> Items => items;
    public int SignalCount { get; private set; }

    public IEnumerable<ExplorerItem> Search(ExplorerSection section, string query, string? kind = null)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return items.Where(x => x.Section == section && (kind == null || x.Kind == kind) &&
            words.All(w => x.Title.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                x.Details.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                x.Kind.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    public static async Task<KnxExplorer> LoadAsync(ShesDbContext db, Guid projectId,
        Func<string, string> text, CancellationToken token = default)
    {
        var sites = await db.KnxInstallations.Where(i => i.ProjectId == projectId)
            .AsNoTrackingWithIdentityResolution().AsSplitQuery()
            .Include(i => i.Areas).ThenInclude(a => a.Lines).ThenInclude(l => l.Segments)
            .Include(i => i.GroupRanges)
            .Include(i => i.GroupAddresses).ThenInclude(a => a.DatapointTypes)
            .Include(i => i.Participants).ThenInclude(p => p.Device)
            .Include(i => i.Participants).ThenInclude(p => p.Product)
            .Include(i => i.Participants).ThenInclude(p => p.Channels)
            .Include(i => i.Participants).ThenInclude(p => p.Objects).ThenInclude(o => o.DatapointTypes)
            .Include(i => i.Participants).ThenInclude(p => p.Objects).ThenInclude(o => o.Associations)
            .OrderBy(i => i.Name).ThenBy(i => i.Id).ToListAsync(token);
        var last = await db.KnxImportRuns.AsNoTracking().Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.Revision).FirstOrDefaultAsync(token);
        var retired = KnxRevision.Decode(last).Values.Where(r => !r.Active).ToArray();
        var hidden = retired.Where(r => r.LinkedAddress == null).Select(r => r.Id).ToHashSet();
        var links = retired.Select(r => (r.Id, r.LinkedAddress)).ToHashSet();
        var explorer = new KnxExplorer(projectId);
        foreach (var t in await db.KnxDpts.ToListAsync(token))
            explorer.Functions.Types.Add(t.Id, t.Code);
        var locations = await db.ProjectItems.Where(x => x.ProjectId == projectId && !x.EtsInactive && !(x is Device))
            .Select(x => new { x.Id, x.Name, x.ParentId }).ToDictionaryAsync(x => x.Id, token);
        foreach (var location in locations.Values.OrderBy(x => x.Name))
        {
            var path = location.Name;
            var parent = location.ParentId;
            var visited = new HashSet<Guid>();
            while (parent is Guid id && visited.Add(id) && locations.TryGetValue(id, out var item))
            {
                path = item.Name + " / " + path;
                parent = item.ParentId;
            }
            explorer.Functions.Locations.Add(new(location.Id, path));
        }
        foreach (var site in sites)
        {
            token.ThrowIfCancellationRequested();
            if (hidden.Contains(site.Id)) continue;
            if (retired.Length > 0)
            {
                static void Remove<T>(ICollection<T> rows, Func<T, bool> predicate)
                {
                    foreach (var row in rows.Where(predicate).ToArray()) rows.Remove(row);
                }
                Remove(site.GroupAddresses, a => hidden.Contains(a.Id));
                Remove(site.GroupRanges, r => hidden.Contains(r.Id));
                Remove(site.Areas, a => hidden.Contains(a.Id));
                foreach (var area in site.Areas)
                {
                    Remove(area.Lines, l => hidden.Contains(l.Id));
                    foreach (var line in area.Lines) Remove(line.Segments, s => hidden.Contains(s.Id));
                }
                Remove(site.Participants, p => hidden.Contains(p.Id));
                foreach (var p in site.Participants)
                {
                    Remove(p.Channels, c => hidden.Contains(c.Id));
                    Remove(p.Objects, o => hidden.Contains(o.Id));
                    foreach (var o in p.Objects)
                        Remove(o.Associations, a => hidden.Contains(a.GroupAddressId) || links.Contains((o.Id, a.GroupAddressId)));
                }
            }
            explorer.Build(site, text);
        }
        var functions = await explorer.Functions.SynchronizeAsync(db, token);
        foreach (var f in functions.OrderBy(f => f.Status).ThenBy(f => f.Name))
            explorer.ShowFunction(f, text);
        return explorer;
    }

    private static string Lines(params string?[] values) =>
        string.Join("\n", values.Where(v => !string.IsNullOrWhiteSpace(v)));
    private static string Dpt(IEnumerable<KnxDpt> types) =>
        "DPT " + string.Join(", ", types.Select(t => t.Code.ToString()).Order().DefaultIfEmpty("—"));
    private static EtsDatapointType[] Types(IEnumerable<KnxDpt> types) =>
        types.Select(t => new EtsDatapointType(t.Main, t.Sub)).ToArray();

    private void Build(KnxInstallation site, Func<string, string> text)
    {
        ExplorerItem Add(Guid id, ExplorerSection section, string kind, string title, string details)
        {
            var item = new ExplorerItem(section, text(kind), title, Lines(details, site.Name));
            items.Add(item);
            index.Add(id, item);
            return item;
        }
        ExplorerItem? Find(Guid? id) => id.HasValue ? index.GetValueOrDefault(id.Value) : null;
        var root = Add(site.Id, ExplorerSection.Topology, "Installation", site.Name, site.AddressStyle.ToString());
        var lines = site.Areas.SelectMany(a => a.Lines).ToDictionary(l => l.Id);
        foreach (var area in site.Areas.OrderBy(a => a.Number))
        {
            var parent = Add(area.Id, ExplorerSection.Topology, "Area", $"{area.Number} · {area.Name}",
                Lines(area.Description, area.Comment));
            parent.Connect(root);
            foreach (var line in area.Lines.OrderBy(l => l.Number))
            {
                var prefix = $"{area.Number}.{line.Number}";
                var branch = Add(line.Id, ExplorerSection.Topology, "Line", $"{prefix} · {line.Name}",
                    Lines(line.Medium, line.Description, line.Comment));
                branch.Connect(parent);
                foreach (var segment in line.Segments.OrderBy(s => s.Number))
                    Add(segment.Id, ExplorerSection.Topology, "Segment", $"{prefix} / {segment.Number} · {segment.Name}",
                        Lines(segment.Medium, segment.Description, segment.Comment)).Connect(branch);
            }
        }

        foreach (var range in site.GroupRanges.OrderBy(r => r.Start).ThenBy(r => r.SortOrder))
            Add(range.Id, ExplorerSection.Groups, "Range", range.Name ?? "—", $"{range.Start} – {range.End}");
        foreach (var range in site.GroupRanges.OrderBy(r => r.SortOrder))
            Find(range.Id)!.Connect(Find(range.ParentId) ?? root);
        foreach (var a in site.GroupAddresses.OrderBy(a => a.Address.Value))
            Add(a.Id, ExplorerSection.Groups, "Address", $"{a.Address.Format(site.AddressStyle)} · {a.Name}",
                Lines(Dpt(a.DatapointTypes), a.Description)).Connect(Find(a.RangeId) ?? root);

        var devices = new List<EtsDevice>();
        foreach (var p in site.Participants.OrderBy(p => p.LineId is Guid id ? lines[id].Area.Number * 16 + lines[id].Number : 256)
                     .ThenBy(p => p.Number))
        {
            var line = p.LineId is Guid id ? lines[id] : null;
            var pa = line != null && p.Number != null ? $"{line.Area.Number}.{line.Number}.{p.Number}" : "—";
            var device = Add(p.Id, ExplorerSection.Devices, "Device", $"{pa} · {p.Device.Name}",
                Lines(p.Product?.ManufacturerName, p.Product?.Name, p.Product?.OrderNumber ?? p.Device.OrderNumber,
                    p.SerialNumber, p.ApplicationRefId, p.InstallationHints, p.AddressIssue == KnxAddressIssue.None ? null : p.AddressIssue.ToString()));
            device.Connect(Find(p.SegmentId) ?? Find(p.LineId) ?? root);
            foreach (var c in p.Channels.OrderBy(c => c.Number))
                Add(c.Id, ExplorerSection.Devices, "Channel", $"{pa} · {c.Name ?? c.ExternalId}", c.Number ?? "").Connect(device);

            var objects = new List<EtsComObject>();
            foreach (var o in p.Objects.OrderBy(o => o.Number))
            {
                string Flag(string key, bool? value) => text(key) + (value == null ? " ?" : value.Value ? " +" : " −");
                var flags = string.Join("   ", Flag("Communication", o.Communication), Flag("Read", o.Read),
                    Flag("Write", o.Write), Flag("Transmit", o.Transmit), Flag("Update", o.Update), Flag("Init", o.ReadOnInit));
                var item = Add(o.Id, ExplorerSection.Objects, "Object", $"{pa} · {text("Object")} {o.Number} · {o.Name}",
                    Lines(Dpt(o.DatapointTypes), o.FunctionText, o.BitLength is int bits ? $"{bits} bit" : null, flags, p.Device.Name, o.ExternalId));
                item.Connect(device);
                item.Connect(Find(o.ChannelId));
                var associations = o.Associations.OrderBy(a => a.SortOrder).ToArray();
                foreach (var link in associations)
                {
                    var direction = text(link.IsSending switch { true => "Sending", false => "Receiving", _ => "Address" });
                    item.Connect(Find(link.GroupAddressId), direction, direction);
                }
                objects.Add(new(o.Id.ToString(), o.Number, o.ChannelId?.ToString(), o.Name, o.FunctionText,
                    o.BitLength, o.Communication, o.Read, o.Write, o.Transmit, o.Update, o.ReadOnInit,
                    Types(o.DatapointTypes), associations.Select(a => new EtsAssociation(a.GroupAddressId.ToString(),
                        a.IsSending == true, a.SortOrder)).ToArray()));
            }
            devices.Add(new EtsDevice(p.Id.ToString(), p.Device.Name, null, null, null, null,
                line?.Area.Number, line?.Number, p.Number) { Objects = objects });
        }

        // Local IDs also work for migrated records with missing or repeated ETS references.
        var snapshot = new EtsInstallation(site.Id.ToString(), site.Name, null, [], devices, [])
        {
            GroupAddresses = site.GroupAddresses.OrderBy(a => a.Address.Value).Select(a => new EtsGroupAddress(
                a.Id.ToString(), null, a.Address.Value, a.Name, a.Description, Types(a.DatapointTypes))).ToArray()
        };
        var analysis = KnxAnalyzer.Analyze(new EtsProject("", "", 0, [], devices, [], []) { Installations = [snapshot] });
        SignalCount += analysis.Signals.Count;
        foreach (var f in analysis.Findings)
        {
            var target = index[Guid.Parse(f.AddressId ?? f.ObjectId!)];
            var kind = text(f.Kind.ToString());
            var finding = new ExplorerItem(ExplorerSection.Findings, kind, target.Title, Lines(target.Details, text("Hint" + f.Kind)));
            items.Add(finding);
            finding.Connect(target);
            if (f.ObjectId != null && f.AddressId != null) finding.Connect(index[Guid.Parse(f.ObjectId)]);
            else if (f.AddressId != null)
                foreach (var link in target.Links.Where(l => l.Target.Section == ExplorerSection.Objects))
                    finding.Connect(link.Target, link.Label + " · " + link.Target.Details.Split('\n')[0]);
        }
        Functions.Register(site, index, analysis);
    }

    private void ShowFunction(BuildingFunction f, Func<string, string> text)
    {
        var issue = Functions.Check(f, true);
        var readiness = f.Status == FunctionStatus.Confirmed && issue == null
            ? text("Ready") : issue == null ? text("Review") : text("Issue" + issue);
        var place = Functions.Locations.FirstOrDefault(l => l.Id == f.LocationId)?.Title;
        var item = new ExplorerItem(ExplorerSection.Suggestions, text(f.Kind), f.Name,
            Lines(text(f.Status.ToString()), place, readiness, index.GetValueOrDefault(f.InstallationId)?.Title))
            { Function = f };
        items.Add(item);
        foreach (var b in f.Bindings.OrderBy(b => b.Role))
        {
            var role = text(b.Role);
            var dpt = b.DptId is Guid id ? Functions.Types[id].ToString() : "—";
            item.Connect(index.GetValueOrDefault(b.GroupAddressId), $"{role} · {text(b.IsTarget ? "Target" : "Listen")} · DPT {dpt}{(b.AllowRead ? " · " + text("Read") : "")}");
            if (b.ComObjectId is Guid obj) item.Connect(index.GetValueOrDefault(obj), role);
        }
        foreach (var p in f.Ports)
        {
            item.Connect(index.GetValueOrDefault(p.ParticipantId), p.Output);
            if (p.ChannelId is Guid channel) item.Connect(index.GetValueOrDefault(channel), p.Output);
        }
    }
}
