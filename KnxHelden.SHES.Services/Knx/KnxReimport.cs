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

public enum ImportChange { Added, Changed, Missing, Conflict, Preserved }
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
    private readonly List<RevisionChange> changes = [];
    public IReadOnlyList<RevisionChange> Changes => changes;
    public IReadOnlyList<EtsWarning> Warnings => file.Project.Warnings;
    public bool MappingInvalid { get; }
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
        var warnings = file.Project.Warnings.ToList();
        var known = await db.EtsImportMappings.AsNoTracking().Where(m => m.ProjectId == projectId).ToListAsync();
        var mappings = new List<EtsImportMapping>();
        var mapped = KnxProjectMapper.Map(file.Project, await db.Manufacturers.AsNoTracking().ToListAsync(), warnings, mappings, known);
        file = file with { Project = file.Project with { Warnings = warnings } };
        var next = KnxRevision.Stage(db, mapped, mappings);
        var old = await KnxRevision.Existing(db, projectId, known);
        return new KnxReimport(project, file, last, old, next, mapped.Id);
    }

    private KnxReimport(Project project, EtsFile file, KnxImportRun? last, RevisionGraph old, RevisionGraph next,
        Guid mappedId)
    {
        projectId = project.Id;
        this.file = file;
        existing = old;
        incoming = next;
        Legacy = last == null;
        Revision = (last?.Revision ?? 0) + 1;
        previous = KnxRevision.Decode(last, old);
        // Older manifests omitted functions even when the archive already contained them.
        var backfill = last?.FileHash == file.Hash && last.FullImport &&
            next.Rows.Any(x => x.Value.Entity is BuildingFunction && !old.Rows.ContainsKey(x.Key));
        Identical = last?.FileHash == file.Hash && last.FullImport && !backfill;
        accepted = new(previous);
        version = KnxRevision.Hash(new
        {
            last?.Id, last?.Manifest, mappings = KnxRevision.MappingHash(old.Mappings), project.Number, project.Name,
            rows = old.Rows.OrderBy(x => x.Key).Select(x => new { x.Key, x.Value.Stamp })
        });
        ids[mappedId] = projectId;
        void Block(string key, string reason) => changes.Add(new(ImportChange.Conflict, key, reason));
        var sources = old.Mappings.Where(m => m.EntityType == "Project").ToArray();
        MappingInvalid = sources.Length != 1 || sources[0].EntityId != projectId || sources[0].ParentId != projectId ||
            sources[0].ExternalId != file.Project.Id || old.Ambiguous.Count != 0 || next.Ambiguous.Count != 0 ||
            (last != null && last.SourceId != projectId.ToString() && last.SourceId != file.Project.Id);
        if (MappingInvalid)
        {
            Identical = false;
            Block("Identity", project.Name);
            return;
        }
        if (!file.Project.FullImport || !file.Project.Installations.Any() || file.Project.Warnings.Any(w => w.Code is
            EtsWarningCode.MissingObject or EtsWarningCode.MissingGroupAddress or EtsWarningCode.MissingDevice or
            EtsWarningCode.MissingApplication or EtsWarningCode.MissingHardwareProgram or EtsWarningCode.MissingProduct))
            Block("Incomplete", file.Project.Name);
        if (!old.Rows.Any(x => next.Rows.ContainsKey(x.Key) &&
            (x.Value.Entity is KnxParticipant or KnxGroupAddress or BuildingFunction ||
             (backfill && x.Value.Entity is ProjectItem))))
            Block("Identity", file.Project.Name);

        foreach (var (key, row) in next.Rows)
            if (row.Entity is EntityBase entity && old.Rows.TryGetValue(key, out var match))
                ids[entity.Id] = match.Stamp.Id;

        // A hardware identity must not silently move to a new participant, even
        // when the new participant also has a different individual address.
        var owners = old.Mappings.Where(m => m.EntityType == "ParticipantUnique")
            .ToDictionary(m => (m.ParentId, m.ExternalId), m => m.EntityId);
        foreach (var m in next.Mappings.Where(m => m.EntityType == "ParticipantUnique"))
            if (owners.TryGetValue((Local(m.ParentId), m.ExternalId), out var ownerId) && ownerId != Local(m.EntityId))
            {
                Block("Identity", project.Name);
                return;
            }

        foreach (var (key, row) in next.Rows.ToArray())
        {
            if (row.Entity is KnxFunctionType) row.Values["ExternalId"] = Local(row.Stamp.Id).ToString();
            if (row.Entity is KnxInstallation && row.Values["DefaultLineRefId"] is string line &&
                Guid.TryParse(line, out var lineId)) row.Values["DefaultLineRefId"] = Local(lineId).ToString();
            var stamp = row.Stamp with
            {
                Fingerprint = RevisionGraph.Fingerprint(row.Entity, row.Values, row.Types, Local),
                Id = Local(row.Stamp.Id),
                Parent = row.Stamp.Parent is Guid p ? Local(p) : null,
                LinkedAddress = row.Stamp.LinkedAddress is Guid a ? Local(a) : null
            };
            next.Rows[key] = row with { Stamp = stamp };
            accepted[stamp.LocalKey] = stamp;
            if (!old.Rows.TryGetValue(key, out var match))
            {
                changes.Add(new(ImportChange.Added, stamp.LocalKey, stamp.Label));
                continue;
            }
            if (Legacy && row.Entity is ProjectItem and not Device)
                changes.Add(new(ImportChange.Preserved, stamp.LocalKey, match.Stamp.Label));
            if (match.Type != row.Type || (row.Entity is KnxParticipant n && match.Entity is KnxParticipant o &&
                (Different(n.SerialNumber, o.SerialNumber) ||
                 Different(next.UniqueIds.GetValueOrDefault(n.Id), old.UniqueIds.GetValueOrDefault(o.Id)) ||
                 (n.ProductId is Guid product && o.ProductId is Guid other && Local(product) != other))))
                Block("Identity", stamp.Label);
            var baseline = previous.GetValueOrDefault(match.Stamp.LocalKey) ?? match.Stamp;
            if (baseline.Active && baseline.Fingerprint == stamp.Fingerprint) Unchanged++;
            else
            {
                changes.Add(new(ImportChange.Changed, stamp.LocalKey, $"{baseline.Label} → {stamp.Label}"));
            }
            if (row.Entity is ProjectItem or BuildingFunction && (Legacy || match.Stamp.Name != baseline.Name || match.Stamp.Parent != baseline.Parent))
                if ((!Legacy || row.Entity is Device) && (match.Stamp.Name != stamp.Name || match.Stamp.Parent != stamp.Parent))
                    changes.Add(new(ImportChange.Preserved, stamp.LocalKey, match.Stamp.Label));
        }
        foreach (var (key, row) in old.Rows)
        {
            if (next.Rows.ContainsKey(key)) continue;
            var baseline = previous.GetValueOrDefault(row.Stamp.LocalKey) ?? row.Stamp;
            accepted[baseline.LocalKey] = baseline with { Active = false, Label = row.Stamp.Label };
            if (!baseline.Active) continue;
            changes.Add(new(ImportChange.Missing, baseline.LocalKey, baseline.Label));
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
                Block("Address", row.Stamp.Label);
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
        foreach (var (key, row) in existing.Rows)
        {
            if (row.Entity is BuildingFunction function) function.EtsInactive = !incoming.Rows.ContainsKey(key);
            if (row.Entity is KnxSignalBinding binding) binding.EtsInactive = !incoming.Rows.ContainsKey(key);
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
                if (current != null && entity is ProjectItem or BuildingFunction)
                {
                    var baseline = previous.GetValueOrDefault(current.Stamp.LocalKey);
                    var update = name switch
                    {
                        "Name" => baseline != null && baseline.Name == current.Stamp.Name,
                        "Kind" or "FunctionTypeId" when entity is BuildingFunction => true,
                        "ParentId" or "LocationId" => baseline != null && baseline.Parent == current.Stamp.Parent,
                        _ => false
                    };
                    if (!update) continue;
                }
                if (current != null && entity is KnxSignalBinding && name != nameof(KnxSignalBinding.EtsName))
                    continue;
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
        var mappings = existing.Mappings.ToList();
        var indexed = mappings.Select(m => (m.EntityType, m.EntityId)).ToHashSet();
        foreach (var m in incoming.Mappings)
        {
            var entity = Local(m.EntityId);
            if (!indexed.Add((m.EntityType, entity))) continue;
            var mapping = new EtsImportMapping
            {
                Id = m.Id, ProjectId = projectId, ParentId = Local(m.ParentId), EntityId = entity,
                EntityType = m.EntityType, KeyKind = m.KeyKind, ExternalId = m.ExternalId
            };
            db.EtsImportMappings.Add(mapping);
            mappings.Add(mapping);
        }
        var summary = string.Join(", ", changes.GroupBy(c => c.Change).Select(g => $"{g.Key} {g.Count()}"));
        db.KnxImportRuns.Add(KnxRevision.Run(projectId, file, Revision, accepted, mappings, summary));
        await db.SaveChangesAsync();
    }
}
