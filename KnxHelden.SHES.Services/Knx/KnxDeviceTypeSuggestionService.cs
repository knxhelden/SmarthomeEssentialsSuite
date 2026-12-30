#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Services.Knx;

[Flags]
public enum DeviceTypeDataIssue
{
    None = 0,
    MissingProduct = 1,
    InvalidCatalog = 2,
    InvalidPrograms = 4,
    MissingApplication = 8,
    UnresolvedVariant = 16
}

public sealed record KnxDeviceTypeSuggestion(Guid DeviceId, Guid ParticipantId,
    DeviceTypeResolution Recommendation, DeviceTypeDataIssue Issues);

public sealed record DeviceDetectionProgress(int Completed, int Total, Guid? CurrentDeviceId);

/// <summary>Produces independent proposals without changing the saved project decisions.</summary>
public sealed class KnxDeviceTypeSuggestionService(ShesDbContext db)
{
    internal CatalogStore Catalog { get; init; } = OfficialCatalog.Local;

    public async Task<IReadOnlyList<KnxDeviceTypeSuggestion>> SuggestAsync(Guid projectId,
        IReadOnlyCollection<Guid>? deviceIds = null, CancellationToken cancellation = default,
        IProgress<DeviceDetectionProgress>? progress = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var snapshot = Catalog.Snapshot();
        var query = db.KnxParticipants.AsNoTracking()
            .Where(p => p.ProjectId == projectId && !p.Device.EtsInactive);
        if (deviceIds != null)
            query = query.Where(p => deviceIds.Contains(p.DeviceId));

        var participants = await query.Include(p => p.Device).ThenInclude(d => d.Manufacturer).ToListAsync(cancellation);
        var byDevice = participants.ToLookup(p => p.DeviceId);
        var targets = deviceIds?.Distinct().ToArray() ?? byDevice.Select(g => g.Key).ToArray();
        if (targets.Length == 0) return [];

        var products = await db.KnxProducts.AsNoTracking().Where(p => p.ProjectId == projectId)
            .ToDictionaryAsync(p => p.Id, p => ReadProduct(p), cancellation);
        var byReference = products.Values.ToDictionary(p => p.Product.Id);
        var directory = new ManufacturerDirectory(await db.Manufacturers.AsNoTracking().ToListAsync(cancellation));
        var rules = new PersonalCatalog(db).Read()
            .Where(r => directory.Find(r.ManufacturerName) != null)
            .ToDictionary(r => ProductKey.Create(r.ManufacturerName, r.OrderNumber)!, r => r.Type);
        // Official releases may use an alias of a locally renamed manufacturer.
        var official = snapshot.Products.GroupBy(pair => ProductKey.Create(
                directory.Find(pair.Key.ManufacturerName)?.Name ?? pair.Key.ManufacturerName, pair.Key.OrderNumber)!)
            .ToDictionary(g => g.Key, g => g.All(p => p.Value == g.First().Value)
                ? g.First().Value : Models.Enumerations.DeviceType.Unknown);
        var resolver = new KnxDeviceTypeResolver(snapshot, official, new PersonalCatalogRule(rules));
        var applications = await db.KnxApplications.AsNoTracking().Where(a => a.ProjectId == projectId)
            .ToDictionaryAsync(a => a.ExternalId, a => new EtsApplication(a.ExternalId, a.Name,
                a.Number, a.Version, a.MaskVersion, a.ProgramType), cancellation);

        var objects = (await query.SelectMany(p => p.Objects)
            .Where(o => o.ChannelId != null && o.Communication != false && (o.Write == true || o.Transmit == true))
            .Select(o => new { o.ParticipantId, Evidence = new ObjectEvidence(o.ChannelId, o.FunctionText,
                o.Name, o.Communication, o.Write, o.Transmit) })
            .ToListAsync(cancellation)).ToLookup(o => o.ParticipantId, o => o.Evidence);

        var results = new List<KnxDeviceTypeSuggestion>(participants.Count);
        for (var index = 0; index < targets.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var deviceId = targets[index];
            progress?.Report(new(index, targets.Length, deviceId));
            foreach (var participant in byDevice[deviceId])
            {
                cancellation.ThrowIfCancellationRequested();
                results.Add(ResolveParticipant(participant));
            }
        }
        cancellation.ThrowIfCancellationRequested();
        progress?.Report(new(targets.Length, targets.Length, null));
        return results;

        KnxDeviceTypeSuggestion ResolveParticipant(KnxParticipant participant)
        {
            var stored = participant.ProductId is Guid id
                ? products.GetValueOrDefault(id)
                : byReference.GetValueOrDefault(participant.ProductRefId ?? "");
            var product = stored?.Product;
            if (product != null)
            {
                var name = participant.Device.Manufacturer?.Name ?? product.ManufacturerName;
                product = product with { ManufacturerName = directory.Find(name)?.Name };
            }
            var issues = stored?.Issues ?? DeviceTypeDataIssue.MissingProduct;
            var ids = participant.ApplicationRefIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
            if (ids.Length == 0 && !string.IsNullOrWhiteSpace(participant.ApplicationRefId))
                ids = [participant.ApplicationRefId];

            var programId = participant.HardwareProgramRefId;
            var programs = product?.Hardware?.Programs ?? [];
            if (programId == null)
            {
                var candidates = programs.Where(p => ids.All(p.ApplicationIds.Contains)).ToArray();
                if (candidates.Length == 1) programId = candidates[0].Id;
            }
            var active = programs.FirstOrDefault(p => p.Id == programId);
            if (active != null)
            {
                if (ids.Length == 0)
                    ids = active.ApplicationIds.ToArray();
                else if (active.ApplicationIds.Count > 0 && ids.Except(active.ApplicationIds).Any())
                {
                    issues |= DeviceTypeDataIssue.UnresolvedVariant;
                    ids = ids.Intersect(active.ApplicationIds).ToArray();
                }
            }
            else if (programs.Count > 0)
                issues |= DeviceTypeDataIssue.UnresolvedVariant;
            if (programId == null && product != null &&
                (programs.Count > 1 || product.CatalogItems.Select(c => c.HardwareProgramId)
                    .OfType<string>().Distinct().Skip(1).Any()))
            {
                // A catalog entry for an arbitrary variant is not evidence for this participant.
                issues |= DeviceTypeDataIssue.UnresolvedVariant;
                var name = product.Name == product.CatalogItems.FirstOrDefault()?.Name ? null : product.Name;
                product = product with { Name = name, CatalogItems = product.CatalogItems
                    .Where(c => c.HardwareProgramId == null).ToArray() };
            }
            if (ids.Any(id => !applications.ContainsKey(id)))
                issues |= DeviceTypeDataIssue.MissingApplication;

            var recommendation = resolver.Resolve(new(product, programId, ids, applications)
            {
                Objects = objects[participant.Id]
            });
            return new(participant.DeviceId, participant.Id, recommendation, issues);
        }
    }

    private sealed record StoredProduct(EtsProduct Product, DeviceTypeDataIssue Issues);

    private static StoredProduct ReadProduct(KnxProductInfo row)
    {
        var issues = DeviceTypeDataIssue.None;
        var catalog = ReadList<EtsCatalogItem>(row.CatalogItemsJson, DeviceTypeDataIssue.InvalidCatalog, ref issues);
        var programs = ReadList<EtsHardwareProgram>(row.HardwareProgramsJson, DeviceTypeDataIssue.InvalidPrograms, ref issues);
        if (programs.Any(p => string.IsNullOrWhiteSpace(p.Id) || p.ApplicationIds == null ||
            p.ApplicationIds.Any(string.IsNullOrWhiteSpace)))
        {
            issues |= DeviceTypeDataIssue.InvalidPrograms;
            programs = [];
        }
        var product = new EtsProduct(row.ExternalId, row.Name, row.OrderNumber)
        {
            ManufacturerName = row.ManufacturerName,
            CatalogItems = catalog,
            Hardware = new(row.HardwareRefId, row.HardwareName, row.HardwareSerialNumber, row.HardwareVersion,
                row.BusCurrent, row.IsCoupler, row.IsPowerSupply, row.IsAccessory, programs)
        };
        return new(product, issues);
    }

    private static T[] ReadList<T>(string? json, DeviceTypeDataIssue issue, ref DeviceTypeDataIssue issues)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var entries = JsonSerializer.Deserialize<T[]>(json);
            if (entries != null && !entries.Contains(null)) return entries;
        }
        catch (JsonException)
        {
            // Keep the remaining evidence usable even for damaged legacy metadata.
        }
        issues |= issue;
        return [];
    }
}
