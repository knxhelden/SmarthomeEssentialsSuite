#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Services.Knx;

public enum ImportChange { Added, Changed, Missing, Conflict, Preserved, Review }
public sealed record RevisionChange(ImportChange Change, string Key, string Description);

public sealed class KnxReimport
{
    private readonly RevisionGraph incoming;
    private readonly RevisionGraph existing;
    private readonly Guid projectId;
    private readonly EtsFile file;
    private readonly string version;
    private readonly Dictionary<Guid, Guid> ids = [];
    private readonly Dictionary<string, SourceStamp> previous;
    private readonly Dictionary<string, SourceStamp> accepted;
    private readonly List<BuildingFunction> affected = [];
    private readonly List<RevisionChange> changes = [];
    public IReadOnlyList<RevisionChange> Changes => changes;
    public bool Legacy { get; }
    public bool Identical { get; }
    public int Revision { get; }
    public int Unchanged { get; private set; }
    public bool CanApply => !Identical && !changes.Any(c => c.Change == ImportChange.Conflict);
    private Guid Local(Guid id) => ids.GetValueOrDefault(id, id);

    public static async Task<KnxReimport> PreviewAsync(ShesDbContext db, Guid projectId, EtsFile file)
    {
        if (db.ChangeTracker.HasChanges()) throw new InvalidOperationException();
        db.ChangeTracker.Clear();
        var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
        var last = await db.KnxImportRuns.AsNoTracking().Where(r => r.ProjectId == projectId)
            .OrderByDescending(r => r.Revision).FirstOrDefaultAsync();
        var mapped = KnxProjectMapper.Map(file.Project, await db.Manufacturers.AsNoTracking().ToListAsync());
        var next = KnxRevision.Stage(db, mapped);
        var old = await KnxRevision.Existing(db, projectId, last == null ? next : null);
        var functions = await db.BuildingFunctions.AsTracking().Where(f => f.ProjectId == projectId)
            .Include(f => f.Bindings).Include(f => f.Ports).AsSplitQuery().ToListAsync();
        return new KnxReimport(project, file, last, old, next, mapped.Id, functions);
    }

    private KnxReimport(Project project, EtsFile file, KnxImportRun? last, RevisionGraph old, RevisionGraph next,
        Guid mappedId, List<BuildingFunction> functions)
    {
        projectId = project.Id;
        this.file = file;
        existing = old;
        incoming = next;
        Legacy = last == null;
        Revision = (last?.Revision ?? 0) + 1;
        Identical = last?.FileHash == file.Hash && last.FullImport;
        previous = KnxRevision.Decode(last);
        accepted = new(previous);
        version = KnxRevision.Hash(new
        {
            last?.Id, project.Number, project.Name,
            rows = old.Rows.OrderBy(x => x.Key).Select(x => new { x.Key, x.Value.Stamp }),
            functions = functions.OrderBy(f => f.Id).Select(f => new
            {
                f.Id, f.Name, f.Status, f.Kind, f.LocationId,
                bindings = f.Bindings.OrderBy(b => b.Id), ports = f.Ports.OrderBy(p => p.Id)
            })
        });
        ids[mappedId] = projectId;
        void Block(string key, string reason) => changes.Add(new(ImportChange.Conflict, key, reason));
        if (last != null && last.SourceId != file.Project.Id) Block("Source", file.Project.Id);
        if (!file.Project.FullImport || !file.Project.Installations.Any() || file.Project.Warnings.Any(w => w.Code is
            EtsWarningCode.MissingObject or EtsWarningCode.MissingGroupAddress or EtsWarningCode.MissingDevice or
            EtsWarningCode.MissingApplication or EtsWarningCode.MissingHardwareProgram or EtsWarningCode.MissingProduct))
            Block("Incomplete", file.Project.Name);
        foreach (var key in old.Ambiguous.Concat(next.Ambiguous).Distinct()) Block("Identity", key);
        if (!old.Rows.Any(x => x.Value.Entity is KnxParticipant or KnxGroupAddress && next.Rows.ContainsKey(x.Key)))
            Block("Identity", file.Project.Name);

        foreach (var (key, row) in next.Rows)
            if (row.Entity is EntityBase entity && old.Rows.TryGetValue(key, out var match))
                ids[entity.Id] = match.Stamp.Id;

        var touched = new HashSet<Guid>();
        foreach (var (key, row) in next.Rows)
        {
            var stamp = row.Stamp with
            {
                Id = Local(row.Stamp.Id),
                Parent = row.Stamp.Parent is Guid p ? Local(p) : null,
                LinkedAddress = row.Stamp.LinkedAddress is Guid a ? Local(a) : null
            };
            accepted[key] = stamp;
            if (!old.Rows.TryGetValue(key, out var match))
            {
                changes.Add(new(ImportChange.Added, key, stamp.Label));
                touched.Add(stamp.Id);
                continue;
            }
            if (Legacy && row.Entity is ProjectItem and not Device)
                changes.Add(new(ImportChange.Preserved, key, match.Stamp.Label));
            if (match.Type != row.Type || (row.Entity is KnxParticipant n && match.Entity is KnxParticipant o &&
                (Different(n.SerialNumber, o.SerialNumber) || Different(n.UniqueId, o.UniqueId) ||
                 Different(n.ProductRefId, o.ProductRefId))))
                Block("Identity", key);
            var baseline = previous.GetValueOrDefault(key) ?? match.Stamp;
            if (baseline.Active && baseline.Fingerprint == stamp.Fingerprint) Unchanged++;
            else
            {
                changes.Add(new(ImportChange.Changed, key, $"{baseline.Label} → {stamp.Label}"));
                touched.Add(stamp.Id);
            }
            if (row.Entity is ProjectItem && (Legacy || match.Stamp.Name != baseline.Name || match.Stamp.Parent != baseline.Parent))
                if ((!Legacy || row.Entity is Device) && (match.Stamp.Name != stamp.Name || match.Stamp.Parent != stamp.Parent))
                    changes.Add(new(ImportChange.Preserved, key, match.Stamp.Label));
        }
        foreach (var (key, row) in old.Rows)
        {
            if (next.Rows.ContainsKey(key)) continue;
            var baseline = previous.GetValueOrDefault(key) ?? row.Stamp;
            accepted[key] = baseline with { Active = false };
            if (!baseline.Active) continue;
            changes.Add(new(ImportChange.Missing, key, baseline.Label));
            touched.Add(baseline.Id);
        }

        // Retired rows keep their keys. Reusing an address for a different source needs review.
        var reservations = new Dictionary<(Guid Parent, Type Type, int Number), string>();
        (Guid, Type, int)? Reservation(object item, Func<Guid, Guid> map) => item switch
        {
            KnxGroupAddress a => (map(a.InstallationId), typeof(KnxGroupAddress), a.Address.Value),
            KnxParticipant { LineId: Guid line, Number: int number } => (map(line), typeof(KnxParticipant), number),
            KnxArea a => (map(a.InstallationId), typeof(KnxArea), a.Number),
            KnxLine l => (map(l.AreaId), typeof(KnxLine), l.Number),
            KnxSegment segment => (map(segment.LineId), typeof(KnxSegment), segment.Number),
            _ => null
        };
        foreach (var (key, row) in old.Rows)
            if (Reservation(row.Entity, id => id) is { } reserved) reservations[reserved] = key;
        foreach (var (key, row) in next.Rows)
            if (Reservation(row.Entity, Local) is { } index && reservations.TryGetValue(index, out var owner) && owner != key)
                Block("Address", $"{row.Stamp.Label} · {owner} → {key}");
        foreach (var f in functions)
        {
            if (!f.Bindings.Any(b => touched.Contains(b.GroupAddressId) || touched.Contains(b.ComObjectId ?? Guid.Empty)) &&
                !f.Ports.Any(p => touched.Contains(p.ParticipantId) || touched.Contains(p.ChannelId ?? Guid.Empty)) &&
                !touched.Contains(f.LocationId ?? Guid.Empty)) continue;
            affected.Add(f);
            changes.Add(new(ImportChange.Review, f.Kind, f.Name));
        }
    }

    private static bool Different(string? a, string? b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && a != b;

    public async Task ApplyAsync(ShesDbContext db)
    {
        if (!CanApply) throw new InvalidOperationException();
        if (db.ChangeTracker.HasChanges()) throw new InvalidOperationException();
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            var checkedPlan = await PreviewAsync(db, projectId, file);
            if (!checkedPlan.CanApply || checkedPlan.version != version) throw new InvalidOperationException("Stale preview");
            await checkedPlan.MergeAsync(db);
            await tx.CommitAsync();
        }
        finally { db.ChangeTracker.Clear(); }
    }

    private async Task MergeAsync(ShesDbContext db)
    {
        var catalog = await db.KnxDpts.AsTracking().ToDictionaryAsync(t => t.Code);
        foreach (var m in incoming.Manufacturers) db.Manufacturers.Add(m);
        foreach (var f in affected.Where(x => x.Status == FunctionStatus.Confirmed)) f.Status = FunctionStatus.Draft;
        foreach (var (key, row) in existing.Rows)
        {
            if (row.Entity is ProjectItem item) item.EtsInactive = !incoming.Rows.ContainsKey(key);
            if (row.Entity is KnxAssociation link && link.IsSending == true &&
                (!incoming.Rows.TryGetValue(key, out var updated) || ((KnxAssociation)updated.Entity).IsSending != true))
                link.IsSending = null;
        }
        await db.SaveChangesAsync();

        foreach (var (key, row) in incoming.Rows)
        {
            var current = existing.Rows.GetValueOrDefault(key);
            if (current != null && current.Stamp.Fingerprint == row.Stamp.Fingerprint) continue;
            var entity = current?.Entity ?? Activator.CreateInstance(row.Type)!;
            var entry = db.Entry(entity);
            foreach (var (name, value) in row.Values)
            {
                if (current != null && entity is ProjectItem)
                {
                    var baseline = previous.GetValueOrDefault(key);
                    var update = name switch
                    {
                        "Name" => baseline != null && baseline.Name == current.Stamp.Name,
                        "ParentId" => baseline != null && baseline.Parent == current.Stamp.Parent,
                        "EtsSpaceKey" => true,
                        _ => false
                    };
                    if (!update) continue;
                }
                if (current != null && entry.Property(name).Metadata.IsKey()) continue;
                entry.Property(name).CurrentValue = value is Guid fk ? Local(fk) : value;
            }
            if (current == null) entry.State = EntityState.Added;
            ICollection<KnxDpt>? types = entity switch
            {
                KnxComObject o => o.DatapointTypes,
                KnxGroupAddress a => a.DatapointTypes,
                _ => null
            };
            if (types == null) continue;
            types.Clear();
            foreach (var code in row.Types)
            {
                if (!catalog.TryGetValue(code, out var dpt))
                {
                    catalog[code] = dpt = new KnxDpt { Code = code };
                    db.Add(dpt);
                }
                types.Add(dpt);
            }
        }
        var summary = string.Join(", ", changes.GroupBy(c => c.Change).Select(g => $"{g.Key} {g.Count()}"));
        db.KnxImportRuns.Add(KnxRevision.Run(projectId, file, Revision, accepted, summary));
        await db.SaveChangesAsync();
    }
}
