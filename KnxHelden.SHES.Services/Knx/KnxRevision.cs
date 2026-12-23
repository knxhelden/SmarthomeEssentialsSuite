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
    bool Active, Guid? LinkedAddress = null);

internal static class KnxRevision
{
    internal static Dictionary<string, SourceStamp> Decode(KnxImportRun? run) => run == null
        ? new() : JsonSerializer.Deserialize<Dictionary<string, SourceStamp>>(run.Manifest)!;

    internal static string Hash(object value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static KnxImportRun Run(Guid project, EtsFile file, int revision,
        Dictionary<string, SourceStamp> manifest, string summary, bool full = true) => new()
    {
        ProjectId = project, SourceId = file.Project.Id, SourceName = file.Project.Name,
        SchemaVersion = file.Project.SchemaVersion, ImportedUtc = DateTime.UtcNow, Revision = revision,
        FileHash = file.Hash, FullImport = full, WarningCount = file.Project.Warnings.Count,
        Manifest = JsonSerializer.Serialize(manifest), Summary = summary
    };

    internal static void RecordInitial(ShesDbContext db, Project project, EtsFile file, bool full)
    {
        var graph = Stage(db, project);
        project.KnxImports.Add(Run(project.Id, file, 1, graph.Rows.ToDictionary(x => x.Key, x => x.Value.Stamp),
            graph.Rows.Count.ToString(), full));
    }

    internal static RevisionGraph Stage(ShesDbContext db, Project project)
    {
        // EF fixes up parent, channel and installation keys before we take the detached snapshot.
        try
        {
            db.Add(project);
            return new RevisionGraph(db, project.Id);
        }
        finally { db.ChangeTracker.Clear(); }
    }

    internal static async Task<RevisionGraph> Existing(ShesDbContext db, Guid id, RevisionGraph? legacySource)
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
        // Older databases did not retain ETS space IDs. Only propose unique full paths
        // of the same kind and require explicit confirmation of the initial link.
        var aliases = new Dictionary<Guid, string>();
        if (legacySource != null)
        {
            static string PathOf(ProjectItem item)
            {
                var visited = new HashSet<Guid>();
                var path = new Stack<string>();
                for (ProjectItem? p = item; p != null && visited.Add(p.Id); p = p.Parent)
                    path.Push(Uri.EscapeDataString(p.Name));
                return string.Join("/", path);
            }
            var local = db.ChangeTracker.Entries<ProjectItem>().Where(e => e.Entity is not Device)
                .ToLookup(e => (e.Metadata.ClrType, PathOf(e.Entity)));
            var spaces = legacySource.Rows.Values.Where(r => r.Entity is ProjectItem and not Device)
                .ToLookup(r => (r.Type, PathOf((ProjectItem)r.Entity)));
            foreach (var group in spaces)
            {
                var matches = local[group.Key].ToArray();
                if (matches.Length == 1 && group.Count() == 1)
                    aliases[matches[0].Entity.Id] = ((ProjectItem)group.Single().Entity).EtsSpaceKey;
            }
        }
        return new RevisionGraph(db, id, aliases);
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

    internal RevisionGraph(ShesDbContext db, Guid project, Dictionary<Guid, string>? aliases = null)
    {
        var entries = db.ChangeTracker.Entries().ToArray();
        Keys[project] = "Project";
        var devices = entries.Select(e => e.Entity).OfType<KnxParticipant>().ToDictionary(x => x.DeviceId);
        var entities = entries.Select(e => e.Entity).OfType<EntityBase>().ToDictionary(x => x.Id);
        string Key(Guid id)
        {
            if (Keys.TryGetValue(id, out var cached)) return cached;
            if (!entities.TryGetValue(id, out var item)) return id.ToString();
            string Part(string parent, string type, object? value) =>
                parent + "/" + type + ":" + Uri.EscapeDataString(value?.ToString() ?? "");
            string key = item switch
            {
                KnxInstallation i => Part("", "Site", i.ExternalId),
                KnxProductInfo p => Part("", "Product", p.ExternalId),
                KnxApplication a => Part("", "Application", a.ExternalId),
                KnxArea a => Part(Key(a.InstallationId), "Area", a.ExternalId ?? a.Number.ToString()),
                KnxLine l => Part(Key(l.AreaId), "Line", l.ExternalId ?? l.Number.ToString()),
                KnxSegment s => Part(Key(s.LineId), "Segment", s.ExternalId ?? s.Number.ToString()),
                KnxParticipant p => Part(Key(p.InstallationId), "Participant", p.ExternalId),
                KnxAdditionalAddress a => Part(Key(a.ParticipantId), "Additional", a.Number?.ToString() ?? a.Name),
                KnxChannel c => Part(Key(c.ParticipantId), "Channel", c.ExternalId),
                KnxComObject o => Part(Key(o.ParticipantId), "Object", o.ExternalId),
                KnxGroupAddress a => Part(Key(a.InstallationId), "Address", a.ExternalId),
                KnxFunctionType t => Part(Key(t.InstallationId), "FunctionType", t.ExternalId),
                BuildingFunction f when f.ExternalId != null => Part(Key(f.InstallationId), "Function", f.ExternalId),
                KnxSignalBinding b when b.FromEts => Part(Key(b.FunctionId), "Role", b.Role) + Key(b.GroupAddressId),
                KnxGroupRange r => Part(Key(r.InstallationId), "Range", r.ExternalId),
                Device d when devices.TryGetValue(d.Id, out var p) => Key(p.Id) + "/Device",
                ProjectItem p when aliases != null && aliases.TryGetValue(p.Id, out var alias) => Part("", "Space", alias),
                ProjectItem p when p.EtsSpaceKey != null => Part("", "Space", p.EtsSpaceKey),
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
            var normalized = values.Where(p => p.Key is not ("Id" or "ManufacturerId" or "EtsInactive"))
                .OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value is Guid fk ? Key(fk) : p.Value);
            if (e.Entity is Device)
            {
                // Recognition is local, not an ETS change. Keep pre-recognition fingerprints compatible.
                normalized[nameof(Device.Type)] = Models.Enumerations.DeviceType.Unknown;
                normalized.Remove(nameof(Device.TypeSource));
                normalized.Remove(nameof(Device.TypeConfidence));
                normalized.Remove(nameof(Device.TypeStatus));
            }
            var name = values.GetValueOrDefault("Name") as string;
            var label = e.Entity switch
            {
                KnxSignalBinding b => b.EtsName ?? b.Role,
                KnxGroupAddress a => $"{a.Address} {a.Name}",
                KnxParticipant p => p.Address?.ToString() ?? p.ExternalId,
                KnxComObject o => $"KO {o.Number} {o.Name}",
                _ => name ?? key
            };
            var stamp = new SourceStamp(id, KnxRevision.Hash(new { normalized, types }), label, name,
                values.GetValueOrDefault(e.Entity is BuildingFunction ? "LocationId" : "ParentId") as Guid?, true, association?.GroupAddressId);
            if (!Rows.TryAdd(key, new(e.Entity, e.Metadata.ClrType, values, types, stamp)))
                Ambiguous.Add(key);
        }
    }
}
