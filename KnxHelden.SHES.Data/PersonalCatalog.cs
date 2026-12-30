#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Data;

public sealed record CatalogEntry(string ManufacturerName, string OrderNumber,
    [property: JsonPropertyName("deviceType")] DeviceType? Type)
{
    internal ProductKey Key() => ProductKey.Create(ManufacturerName, OrderNumber) ?? throw new JsonException();
}

public sealed class PersonalCatalog(ShesDbContext db)
{
    public CatalogMigration Migration => new(db);
    public sealed record Names(string? Manufacturer, string? Product);
    public sealed record Change(CatalogEntry? Before, CatalogEntry Incoming);

    public Func<CatalogEntry, Names> LoadNames()
    {
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        var products = db.KnxProducts.Where(p => p.ManufacturerName != null && p.OrderNumber != null)
            .Select(p => new { p.OrderNumber, p.Name, p.HardwareName, p.ManufacturerName })
            .Distinct().OrderBy(p => p.Name).AsEnumerable()
            .ToLookup(p => ProductKey.Create(directory.Find(p.ManufacturerName)?.Name ?? p.ManufacturerName, p.OrderNumber));
        return entry =>
        {
            var matches = products[entry.Key()];
            return new Names(entry.ManufacturerName, matches.Select(p => p.Name).Concat(matches.Select(p => p.HardwareName))
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)));
        };
    }

    private sealed record Backup(int PersonalCatalogVersion, CatalogEntry[] Rules);
    private sealed record LegacyBackup(int PersonalCatalogVersion, LegacyEntry[] Rules);
    private sealed record LegacyEntry(string ManufacturerId, string OrderNumber, DeviceType? Type, JsonElement Variant = default);
    private static readonly JsonSerializerOptions LegacyFormat = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter<DeviceType>(allowIntegerValues: false) }
    };
    private static readonly JsonSerializerOptions Format = new(LegacyFormat) { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public CatalogEntry[] Read() => (from r in db.PersonalProductRules.AsNoTracking()
        join m in db.Manufacturers on r.ManufacturerId equals m.Id
        orderby m.Name, r.OrderNumber
        select new CatalogEntry(m.Name, r.OrderNumber, r.Type)).ToArray();

    public string Export()
    {
        if (Migration.Required) throw new InvalidOperationException("Review legacy rules before exporting.");
        var rules = Read();
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        foreach (var rule in rules)
        {
            Validate(rule);
            if (directory.Find(rule.ManufacturerName) == null) throw new JsonException();
        }
        return JsonSerializer.Serialize(new Backup(3, rules), Format);
    }

    private static void Validate(CatalogEntry? entry)
    {
        if (entry == null || entry.Key().OrderNumber != entry.OrderNumber ||
            entry.Type is DeviceType t && (t == DeviceType.Unknown || !Enum.IsDefined(t)))
            throw new JsonException();
    }

    public Change[] Preview(string json, IReadOnlyDictionary<string,string>? corrections = null)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        if (root.TryGetProperty("personalCatalogVersion", out _))
        {
            var backup = root.Deserialize<Backup>(Format)!;
            if (backup.PersonalCatalogVersion != 3) throw new JsonException();
            return Changes(backup.Rules.Select(r =>
            {
                Validate(r);
                directory.Resolve(r.ManufacturerName, out var owner);
                if (owner == null) throw new JsonException();
                return r with { ManufacturerName = owner.Name };
            }));
        }
        var old = root.Deserialize<LegacyBackup>(LegacyFormat)!;
        if (old.PersonalCatalogVersion is not (1 or 2) || old.Rules.Any(r => r == null ||
            r.Variant.ValueKind != (old.PersonalCatalogVersion == 1 ? JsonValueKind.Object : JsonValueKind.Undefined)))
            throw new JsonException();
        var migration = new CatalogMigration(db);
        return Changes(migration.Convert(old.Rules.Select(r => new CatalogMigration.LegacyRule(
            r.ManufacturerId, r.OrderNumber, r.Type, false)), corrections));
    }

    private Change[] Changes(IEnumerable<CatalogEntry> incoming)
    {
        var existing = Read().ToDictionary(r => r.Key());
        var changes = new List<Change>();
        foreach (var group in incoming.GroupBy(r => r.Key()))
        {
            var entry = group.First();
            if (group.Any(r => r.Type != entry.Type)) entry = entry with { Type = null };
            Validate(entry);
            var before = existing.GetValueOrDefault(entry.Key());
            if (before == null || before.Type != entry.Type) changes.Add(new(before, entry));
        }
        return changes.ToArray();
    }

    public bool HasManufacturers(IEnumerable<CatalogEntry> entries)
    {
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        return entries.All(entry => directory.Find(entry.ManufacturerName) != null);
    }

    public void Apply(IEnumerable<Change> changes)
    {
        using var transaction = db.Database.BeginTransaction();
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        foreach (var change in changes)
        {
            Validate(change.Incoming);
            var entry = change.Incoming;
            if (change.Before != null)
            {
                if (change.Before.Key() != entry.Key()) throw new InvalidOperationException();
                Update(change.Before, entry.Type);
                continue;
            }
            var owner = EnsureOwner(directory, entry.ManufacturerName);
            db.Database.ExecuteSql($"INSERT INTO PersonalProductRules (ManufacturerId, OrderNumber, Type) VALUES ({owner.Id}, {entry.OrderNumber}, {entry.Type})");
        }
        transaction.Commit();
    }

    internal Manufacturer EnsureOwner(ManufacturerDirectory directory, string name)
    {
        if (directory.Resolve(name, out var owner) == ManufacturerMatch.Created && owner != null)
            db.Database.ExecuteSql($"INSERT OR IGNORE INTO Manufacturers (Id, Name) VALUES ({owner.Id}, {owner.Name})");
        return owner ?? throw new JsonException();
    }

    private IQueryable<PersonalProductRule> Current(CatalogEntry entry)
    {
        var owner = new ManufacturerDirectory(db.Manufacturers.AsNoTracking()).Find(entry.ManufacturerName)
            ?? throw new DbUpdateConcurrencyException();
        return db.PersonalProductRules.Where(r => r.ManufacturerId == owner.Id &&
            r.OrderNumber == entry.OrderNumber && r.Type == entry.Type);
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
