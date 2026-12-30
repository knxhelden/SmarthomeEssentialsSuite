#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Data;

public sealed class UnresolvedManufacturerException(string reference) : Exception
{
    public string Reference { get; } = reference;
}

// The original rows stay intact until the complete conversion has been reviewed and committed.
public sealed class CatalogMigration(ShesDbContext db)
{
    public record LegacyRule(string ManufacturerId, string OrderNumber, DeviceType? Type, bool Pending);
    public sealed record Proposal(CatalogEntry Entry, bool Pending);

    public bool Required => db.Database.SqlQueryRaw<int>("SELECT 1 AS Value FROM LegacyProductRules").Any();

    internal IEnumerable<CatalogEntry> Convert(IEnumerable<LegacyRule> rules, IReadOnlyDictionary<string,string>? corrections)
    {
        var manufacturers = db.Manufacturers.AsNoTracking().ToList();
        var directory = new ManufacturerDirectory(manufacturers);
        var candidates = manufacturers.Select(m => (Id: m.KnxRefId, m.Name))
            .Concat(db.KnxProducts.Select(p => new { p.ManufacturerRefId, p.ManufacturerName })
                .Distinct().AsEnumerable().Select(p => (p.ManufacturerRefId, p.ManufacturerName)))
            .Where(p => !string.IsNullOrWhiteSpace(p.Item1))
            .ToLookup(p => p.Item1.Trim(), p => p.Item2, StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules)
        {
            if (string.IsNullOrWhiteSpace(r.ManufacturerId) || string.IsNullOrWhiteSpace(r.OrderNumber) ||
                r.Type is DeviceType t && (t == DeviceType.Unknown || !Enum.IsDefined(t))) throw new JsonException();
            var id = r.ManufacturerId.Trim();
            var names = candidates[id].Select(n => directory.Find(n)?.Name ?? ManufacturerDirectory.Normalize(n))
                .Where(n => n.Length > 0 && !n.Equals(id, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var value = corrections?.GetValueOrDefault(id) ?? (names.Length == 1 ? names[0] : null);
            directory.Resolve(value, out var owner);
            if (owner == null || ProductKey.Create(owner.Name, r.OrderNumber) == null)
                throw new UnresolvedManufacturerException(id);
            yield return new(owner.Name, r.OrderNumber.Trim(), r.Type);
        }
    }

    public Proposal[] Preview(IReadOnlyDictionary<string,string>? corrections = null)
    {
        var old = db.Database.SqlQueryRaw<LegacyRule>("""
            SELECT r.ManufacturerId, r.OrderNumber, r.Type, p.RequestId IS NOT NULL AS Pending
            FROM LegacyProductRules r LEFT JOIN LegacySuggestions p USING (ManufacturerId, OrderNumber)
            ORDER BY r.ManufacturerId, r.OrderNumber
            """).ToList();
        if (old.Count == 0) return [];
        var current = new PersonalCatalog(db).Read().ToDictionary(r => r.Key());
        return Convert(old, corrections).Zip(old).GroupBy(pair => pair.First.Key()).Select(group =>
        {
            var entry = group.First().First;
            if (group.Any(p => p.First.Type != entry.Type) ||
                current.TryGetValue(entry.Key(), out var existing) && existing.Type != entry.Type)
                entry = entry with { Type = null };
            return new Proposal(entry, entry.Type != null && group.Any(p => p.Second.Pending));
        }).ToArray();
    }

    public void Apply(Proposal[] preview, IReadOnlyDictionary<string,string>? corrections = null)
    {
        using var tx = db.Database.BeginTransaction();
        if (!Preview(corrections).SequenceEqual(preview)) throw new DbUpdateConcurrencyException();
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        var catalog = new PersonalCatalog(db);
        foreach (var (entry, pending) in preview)
        {
            var owner = catalog.EnsureOwner(directory, entry.ManufacturerName);
            // Do not enqueue previously delivered rules. Changed payloads require a fresh request ID.
            var inserted = db.Database.ExecuteSql($"""
                INSERT INTO PersonalProductRules (ManufacturerId, OrderNumber, Type)
                VALUES ({owner.Id}, {entry.OrderNumber}, {entry.Type})
                ON CONFLICT (ManufacturerId, OrderNumber) DO UPDATE SET Type = NULL
                WHERE excluded.Type IS NULL
                """);
            if (!pending && inserted == 1 && entry.Type != null)
                db.Database.ExecuteSql($"DELETE FROM PendingSuggestions WHERE ManufacturerId = {owner.Id} AND OrderNumber = {entry.OrderNumber}");
            if (pending)
                db.Database.ExecuteSql($"""
                    INSERT OR IGNORE INTO PendingSuggestions (ManufacturerId, OrderNumber, RequestId)
                    SELECT {owner.Id}, {entry.OrderNumber}, lower(hex(randomblob(16))) WHERE EXISTS (SELECT 1 FROM ProductSharing)
                    """);
        }
        db.Database.ExecuteSqlRaw("DELETE FROM LegacySuggestions; DELETE FROM LegacyProductRules;");
        tx.Commit();
    }
}
