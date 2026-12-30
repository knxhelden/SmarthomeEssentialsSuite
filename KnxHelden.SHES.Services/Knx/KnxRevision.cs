#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Services.Knx;

// A revision contains identifiers, source labels and fingerprints, never raw XML or credentials.
public sealed record EtsFile(EtsProject Project, string Hash)
{
    public static Task<EtsFile> ReadAsync(string path, string password, EtsImportOptions options) => Task.Run(() =>
    {
        using var stream = File.OpenRead(path);
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        return new EtsFile(new EtsProjectReader().Read(stream, options, password), hash);
    });
}

internal sealed record SourceStamp(Guid Id, string Fingerprint, string Label, string? Name, Guid? Parent,
    bool Active, Guid? LinkedAddress = null)
{
    internal string LocalKey => LinkedAddress is Guid address ? $"{Id:N}/{address:N}" : Id.ToString("N");
}

internal static class KnxRevision
{
    private sealed record Manifest(string MappingHash, Dictionary<string, SourceStamp> Rows);

    internal static string MappingHash(IEnumerable<EtsImportMapping> mappings) =>
        Hash(mappings.OrderBy(m => m.Id).Select(m => new
        {
            m.Id, m.ProjectId, m.EntityType, m.EntityId, m.ParentId, m.KeyKind, m.ExternalId
        }));

    internal static Dictionary<string, SourceStamp> Decode(KnxImportRun? run, RevisionGraph graph)
    {
        if (run == null) return new();
        try
        {
            using var json = JsonDocument.Parse(run.Manifest);
            if (json.RootElement.TryGetProperty("MappingHash", out _))
            {
                var saved = json.Deserialize<Manifest>()!;
                if (saved.MappingHash != MappingHash(graph.Mappings) || saved.Rows == null ||
                    saved.Rows.Count != graph.Rows.Count || graph.Rows.Values.Any(r => !saved.Rows.ContainsKey(r.Stamp.LocalKey)) ||
                    saved.Rows.Any(x => x.Value == null || x.Key != x.Value.LocalKey))
                    graph.Ambiguous.Add("Mapping");
                else return saved.Rows;
            }
            else
            {
                // Older revisions used ETS paths. Validate against the migrated mappings,
                // then retain only the local keys for the next accepted revision.
                var legacy = json.Deserialize<Dictionary<string, SourceStamp>>()!;
                if (legacy.Count != graph.Rows.Count || legacy.Count == 0 || legacy.Any(x => x.Value == null ||
                    !graph.Rows.TryGetValue(x.Key, out var row) || row.Stamp.LocalKey != x.Value.LocalKey))
                    graph.Ambiguous.Add("Mapping");
                else return legacy.Values.ToDictionary(s => s.LocalKey);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            graph.Ambiguous.Add("Mapping");
        }
        return new();
    }

    internal static string Hash(object value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static KnxImportRun Run(Guid project, EtsFile file, int revision,
        Dictionary<string, SourceStamp> manifest, IEnumerable<EtsImportMapping> mappings, string summary, bool full = true) => new()
    {
        ProjectId = project, SourceId = project.ToString(), SourceName = file.Project.Name == file.Project.Id ? "KNX" : file.Project.Name,
        SchemaVersion = file.Project.SchemaVersion, ImportedUtc = DateTime.UtcNow, Revision = revision,
        FileHash = file.Hash, FullImport = full, WarningCount = file.Project.Warnings.Count,
        Manifest = JsonSerializer.Serialize(new Manifest(MappingHash(mappings), manifest)), Summary = summary
    };

    internal static void RecordInitial(ShesDbContext db, Project project, EtsFile file, bool full, List<EtsImportMapping> mappings)
    {
        var graph = Stage(db, project, mappings);
        if (graph.Ambiguous.Count != 0) throw new InvalidOperationException("Ambiguous import identity.");
        db.EtsImportMappings.AddRange(mappings);
        project.KnxImports.Add(Run(project.Id, file, 1, graph.Rows.Values.ToDictionary(x => x.Stamp.LocalKey, x => x.Stamp), mappings,
            graph.Rows.Count.ToString(), full));
    }

    internal static RevisionGraph Stage(ShesDbContext db, Project project, List<EtsImportMapping> mappings)
    {
        // EF fixes up parent, channel and installation keys before we take the detached snapshot.
        try
        {
            db.Add(project);
            return new RevisionGraph(db, project.Id, mappings);
        }
        finally { db.ChangeTracker.Clear(); }
    }

    internal static async Task<RevisionGraph> Existing(ShesDbContext db, Guid id, List<EtsImportMapping> mappings)
    {
        db.ChangeTracker.LazyLoadingEnabled = false;
        await db.ProjectItems.AsTracking().Where(x => x.ProjectId == id).LoadAsync();
        await db.KnxProducts.AsTracking().Where(x => x.ProjectId == id).LoadAsync();
        await db.KnxApplications.AsTracking().Where(x => x.ProjectId == id).LoadAsync();
        await db.KnxInstallations.AsTracking().Where(x => x.ProjectId == id).AsSplitQuery()
            .Include(i => i.Areas).ThenInclude(a => a.Lines).ThenInclude(l => l.Segments)
            .Include(i => i.FunctionTypes)
            .Include(i => i.Functions).ThenInclude(f => f.Bindings)
            .Include(i => i.GroupRanges)
            .Include(i => i.GroupAddresses).ThenInclude(a => a.DatapointTypes)
            .Include(i => i.Participants).ThenInclude(p => p.AdditionalAddresses)
            .Include(i => i.Participants).ThenInclude(p => p.Channels)
            .Include(i => i.Participants).ThenInclude(p => p.Objects).ThenInclude(o => o.DatapointTypes)
            .Include(i => i.Participants).ThenInclude(p => p.Objects).ThenInclude(o => o.Associations)
            .LoadAsync();
        return new RevisionGraph(db, id, mappings);
    }
}

internal sealed record RevisionRow(object Entity, Type Type, Dictionary<string, object?> Values,
    KnxDptId[] Types, SourceStamp Stamp);

internal sealed class RevisionGraph
{
    internal Dictionary<string, RevisionRow> Rows { get; } = new();
    internal List<string> Ambiguous { get; } = [];
    internal Dictionary<Guid, string> Keys { get; } = new();
    internal List<Manufacturer> Manufacturers { get; } = [];

    internal List<EtsImportMapping> Mappings { get; }
    internal Dictionary<Guid, string> UniqueIds { get; } = new();

    internal static string Fingerprint(object entity, Dictionary<string, object?> values, KnxDptId[] types,
        Func<Guid, Guid> local)
    {
        var normalized = values.Where(p => p.Key is not ("Id" or "ManufacturerId" or "EtsInactive"))
            .OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value is Guid fk ? local(fk) : p.Value);
        if (entity is Device)
        {
            foreach (var field in new[] { nameof(Device.Type), nameof(Device.TypeSource),
                nameof(Device.TypeConfidence), nameof(Device.TypeStatus) })
                normalized.Remove(field);
        }
        return KnxRevision.Hash(new { normalized, types });
    }

    internal RevisionGraph(ShesDbContext db, Guid project, List<EtsImportMapping> mappings)
    {
        var entries = db.ChangeTracker.Entries().ToArray();
        Mappings = mappings;
        var index = new Dictionary<Guid, EtsImportMapping>();
        var sources = new HashSet<(string, Guid, string, string)>();
        foreach (var m in mappings)
        {
            if (m.ProjectId != project || string.IsNullOrWhiteSpace(m.ExternalId) ||
                !sources.Add((m.EntityType, m.ParentId, m.KeyKind, m.ExternalId))) Ambiguous.Add("Mapping");
            if (m.EntityType == "ParticipantUnique")
            {
                if (!UniqueIds.TryAdd(m.EntityId, m.ExternalId)) Ambiguous.Add("Mapping");
            }
            else if (!index.TryAdd(m.EntityId, m)) Ambiguous.Add("Mapping");
        }
        Keys[project] = "Project";
        var devices = new Dictionary<Guid, KnxParticipant>();
        foreach (var participant in entries.Select(e => e.Entity).OfType<KnxParticipant>())
            if (!devices.TryAdd(participant.DeviceId, participant)) Ambiguous.Add("Mapping");
        var entities = entries.Select(e => e.Entity).OfType<EntityBase>().ToDictionary(x => x.Id);
        string Key(Guid id)
        {
            if (Keys.TryGetValue(id, out var cached)) return cached;
            if (!entities.TryGetValue(id, out var item)) return id.ToString();
            string Part(string parent, string type, object? value) =>
                parent + "/" + type + ":" + Uri.EscapeDataString(value?.ToString() ?? "");
            string Mapped(string type, Guid parent, int? number = null)
            {
                var prefix = parent == project ? "" : Key(parent);
                if (index.TryGetValue(id, out var identity))
                {
                    if (identity.ParentId != parent || identity.EntityType != type)
                        Ambiguous.Add("Mapping");
                    return Part(prefix, type, identity.KeyKind is "Puid" or "UniqueId"
                        ? identity.KeyKind + ":" + identity.ExternalId : identity.ExternalId);
                }
                if (number.HasValue) return Part(prefix, type, number);
                // An unidentified imported row cannot safely be treated as new.
                Ambiguous.Add("Mapping");
                return id.ToString();
            }
            string key = item switch
            {
                KnxInstallation => Mapped("Site", project),
                KnxProductInfo => Mapped("Product", project),
                KnxApplication => Mapped("Application", project),
                KnxArea a => Mapped("Area", a.InstallationId, a.Number),
                KnxLine l => Mapped("Line", l.AreaId, l.Number),
                KnxSegment s => Mapped("Segment", s.LineId, s.Number),
                KnxParticipant p => Mapped("Participant", p.InstallationId),
                KnxAdditionalAddress a => Part(Key(a.ParticipantId), "Additional", a.Number?.ToString() ?? a.Name),
                KnxChannel c => Mapped("Channel", c.ParticipantId),
                KnxComObject o => Mapped("Object", o.ParticipantId),
                KnxGroupAddress a => Mapped("Address", a.InstallationId),
                KnxFunctionType t when index.ContainsKey(id) => Mapped("FunctionType", t.InstallationId),
                BuildingFunction f when index.ContainsKey(id) => Mapped("Function", f.InstallationId),
                KnxSignalBinding b when b.FromEts => Part(Key(b.FunctionId), "Role", b.Role) + Key(b.GroupAddressId),
                KnxGroupRange r => Mapped("Range", r.InstallationId),
                Device d when devices.TryGetValue(d.Id, out var p) => Key(p.Id) + "/Device",
                ProjectItem when index.ContainsKey(id) => Mapped("Space", project),
                _ => id.ToString()
            };
            return Keys[id] = key;
        }

        foreach (var e in entries)
        {
            if (e.Entity is Manufacturer m) { Manufacturers.Add(m); continue; }
            if (e.Entity is not (ProjectItem or KnxInstallation or KnxProductInfo or KnxApplication or KnxArea or
                KnxLine or KnxSegment or KnxParticipant or KnxAdditionalAddress or KnxChannel or KnxComObject or
                KnxGroupAddress or KnxGroupRange or KnxAssociation or BuildingFunction or KnxFunctionType or KnxSignalBinding)) continue;
            var association = e.Entity as KnxAssociation;
            var id = association?.ComObjectId ?? ((EntityBase)e.Entity).Id;
            var key = Key(id);
            if (key == id.ToString()) continue; // locally created items
            if (association != null) key += "/Link:" + Key(association.GroupAddressId);
            var values = e.Properties.ToDictionary(p => p.Metadata.Name, p => p.CurrentValue);
            var dpts = e.Entity switch
            {
                KnxGroupAddress a => a.DatapointTypes,
                KnxComObject o => o.DatapointTypes,
                _ => Array.Empty<KnxDpt>()
            };
            var types = dpts.Select(t => t.Code).OrderBy(t => t.Main).ThenBy(t => t.Sub).ToArray();
            var name = values.GetValueOrDefault("Name") as string;
            var label = e.Entity switch
            {
                KnxSignalBinding b => b.EtsName ?? b.Role,
                KnxGroupAddress a => $"{a.Address} {a.Name}",
                KnxParticipant p => p.Address?.ToString() ?? "KNX",
                KnxComObject o => $"KO {o.Number} {o.Name}",
                _ => name ?? e.Metadata.ClrType.Name
            };
            var stamp = new SourceStamp(id, Fingerprint(e.Entity, values, types, id => id), label, name,
                values.GetValueOrDefault(e.Entity is BuildingFunction ? "LocationId" : "ParentId") as Guid?, true, association?.GroupAddressId);
            if (!Rows.TryAdd(key, new(e.Entity, e.Metadata.ClrType, values, types, stamp)))
                Ambiguous.Add(key);
        }
    }
}
