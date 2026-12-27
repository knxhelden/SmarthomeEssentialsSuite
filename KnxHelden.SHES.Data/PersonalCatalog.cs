#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Data;

public sealed record CatalogEntry(string ManufacturerId, string OrderNumber, DeviceType? Type)
{
    internal PersonalProductKey Key() => new(ManufacturerId, OrderNumber);
}

public sealed class PersonalCatalog(ShesDbContext db)
{
    // Display metadata stays local and is never part of a rule's identity or backup.
    public sealed record Names(string? Manufacturer, string? Product);

    public Func<CatalogEntry, Names> LoadNames()
    {
        var manufacturers = db.Manufacturers.Where(m => m.KnxRefId != null)
            .Select(m => new { m.KnxRefId, m.Name }).OrderBy(m => m.Name)
            .AsEnumerable().ToLookup(m => m.KnxRefId.Trim(), m => m.Name, StringComparer.OrdinalIgnoreCase);
        var products = db.KnxProducts.Where(p => p.ManufacturerRefId != null && p.OrderNumber != null)
            .Select(p => new { p.ManufacturerRefId, p.OrderNumber, p.Name, p.HardwareName, p.ManufacturerName })
            .Distinct().OrderBy(p => p.Name).ThenBy(p => p.ManufacturerName)
            .AsEnumerable().ToLookup(p => (p.ManufacturerRefId.Trim().ToUpperInvariant(),
                p.OrderNumber.Trim()));

        return entry =>
        {
            var matches = products[(entry.ManufacturerId, entry.OrderNumber)];
            var manufacturer = manufacturers[entry.ManufacturerId].Concat(matches.Select(p => p.ManufacturerName))
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n) && n != entry.ManufacturerId);
            var product = matches.Select(p => p.Name).Concat(matches.Select(p => p.HardwareName))
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            return new Names(manufacturer, product);
        };
    }

    private sealed record Backup(int PersonalCatalogVersion, CatalogEntry[] Rules);
    private sealed record LegacyBackup(int PersonalCatalogVersion, LegacyEntry[] Rules);
    private sealed record LegacyEntry(string ManufacturerId, string OrderNumber, JsonElement Variant, DeviceType? Type);
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter<DeviceType>(allowIntegerValues: false) }
    };

    public CatalogEntry[] Read() => db.PersonalProductRules.AsNoTracking()
        .OrderBy(r => r.ManufacturerId).ThenBy(r => r.OrderNumber)
        .Select(r => new CatalogEntry(r.ManufacturerId, r.OrderNumber, r.Type)).ToArray();

    public string Export() => JsonSerializer.Serialize(new Backup(2, Read()), Format);

    private static void Validate(CatalogEntry entry)
    {
        if (entry == null ||
            string.IsNullOrWhiteSpace(entry.ManufacturerId) ||
            entry.ManufacturerId != entry.ManufacturerId.Trim().ToUpperInvariant() ||
            string.IsNullOrWhiteSpace(entry.OrderNumber) || entry.OrderNumber != entry.OrderNumber.Trim() ||
            entry.Type is DeviceType t && (t == DeviceType.Unknown || !Enum.IsDefined(t)))
            throw new JsonException();
    }

    public sealed record Change(CatalogEntry? Before, CatalogEntry Incoming);

    private static CatalogEntry[] ReadBackup(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("PersonalCatalogVersion", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
            throw new JsonException();
        if (number == 2) return document.RootElement.Deserialize<Backup>(Format)!.Rules;
        if (number != 1) throw new JsonException();

        // Old backups may contain multiple hardware variants for one article.
        var legacy = document.RootElement.Deserialize<LegacyBackup>(Format)!;
        return legacy.Rules.Select(r =>
        {
            if (r == null || r.Variant.ValueKind != JsonValueKind.Object) throw new JsonException();
            var entry = new CatalogEntry(r.ManufacturerId, r.OrderNumber, r.Type);
            Validate(entry);
            return entry;
        }).GroupBy(r => r.Key()).Select(group =>
            group.First() with { Type = group.All(r => r.Type == group.First().Type) ? group.First().Type : null })
            .ToArray();
    }

    public Change[] Preview(string json)
    {
        var incoming = ReadBackup(json);
        var existing = Read().ToDictionary(r => r.Key());
        var seen = new HashSet<PersonalProductKey>();
        var changes = new List<Change>();
        foreach (var entry in incoming)
        {
            Validate(entry);
            var key = entry.Key();
            if (!seen.Add(key)) throw new JsonException();
            var before = existing.GetValueOrDefault(key);
            if (before == null || before.Type != entry.Type) changes.Add(new(before, entry));
        }
        return changes.ToArray();
    }

    // Apply the confirmed type only if the local decision still matches the preview.
    public void Apply(IEnumerable<Change> changes)
    {
        using var transaction = db.Database.BeginTransaction();
        foreach (var change in changes)
        {
            Validate(change.Incoming);
            var key = change.Incoming.Key();
            var type = change.Incoming.Type;
            if (change.Before != null)
            {
                if (change.Before.Key() != key) throw new InvalidOperationException();
                Update(change.Before, type);
            }
            else
            {
                db.PersonalProductRules.Add(new PersonalProductRule
                {
                    ManufacturerId = key.ManufacturerId, OrderNumber = key.OrderNumber,
                    Type = type
                });
            }
        }
        db.SaveChanges();
        transaction.Commit();
    }

    private IQueryable<PersonalProductRule> Current(CatalogEntry entry)
    {
        var key = entry.Key();
        return db.PersonalProductRules.Where(r => r.ManufacturerId == key.ManufacturerId &&
            r.OrderNumber == key.OrderNumber && r.Type == entry.Type);
    }

    private void Update(CatalogEntry entry, DeviceType? type)
    {
        if (Current(entry).ExecuteUpdate(s => s.SetProperty(r => r.Type, type)) != 1)
            throw new DbUpdateConcurrencyException();
    }

    public void Resolve(CatalogEntry entry, DeviceType type)
    {
        Validate(entry with { Type = type });
        Update(entry, type);
    }

    public void Delete(CatalogEntry entry)
    {
        if (Current(entry).ExecuteDelete() != 1) throw new DbUpdateConcurrencyException();
    }
}
