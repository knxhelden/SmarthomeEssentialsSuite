#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Data;

public sealed class ProductSuggestionQueue(ShesDbContext db)
{
    public sealed record Pending(string ManufacturerName, string OrderNumber, DeviceType DeviceType, string RequestId, int Attempts);

    // EF's lazy-loading proxy needs a public, non-sealed SQL projection.
    public record Candidate(Guid ManufacturerId, string ManufacturerName, string OrderNumber,
        int Type, string RequestId, int Attempts);

    // Keep technical references out of both free-text fields, including pasted ETS object paths.
    private static readonly Regex TechnicalReference = new(
        @"(?<![a-z0-9])(?:(?:M|P)-[a-f0-9]{4}(?![a-z0-9])|[a-f0-9]{8}(?:-?[a-f0-9]{4}){3}-?[a-f0-9]{12}(?![a-f0-9]))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public bool Enabled => db.Database.SqlQueryRaw<int>("SELECT Enabled AS Value FROM ProductSharing").Any();

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            db.Database.ExecuteSqlRaw("INSERT OR IGNORE INTO ProductSharing VALUES (1)");
            return;
        }
        using var transaction = db.Database.BeginTransaction();
        db.Database.ExecuteSqlRaw("DELETE FROM ProductSharing");
        db.Database.ExecuteSqlRaw("DELETE FROM PendingSuggestions; DELETE FROM LegacySuggestions");
        transaction.Commit();
    }

    public Pending? Next(long now)
    {
        var due = db.Database.SqlQuery<Candidate>($"""
            SELECT p.ManufacturerId, m.Name AS ManufacturerName, p.OrderNumber, r.Type, p.RequestId, p.Attempts
            FROM PendingSuggestions p JOIN PersonalProductRules r USING (ManufacturerId, OrderNumber)
            JOIN Manufacturers m ON m.Id = p.ManufacturerId
            WHERE EXISTS (SELECT 1 FROM ProductSharing) AND p.RetryAt <= {now} AND r.Type > 0
            ORDER BY p.RetryAt, p.rowid
            """);
        ManufacturerDirectory? directory = null;
        foreach (var row in due)
        {
            var key = ProductKey.Create(row.ManufacturerName, row.OrderNumber);
            var type = (DeviceType)row.Type;
            if (key == null || !Enum.IsDefined(type) || type == DeviceType.Unknown ||
                TechnicalReference.IsMatch(key.ManufacturerName) || TechnicalReference.IsMatch(key.OrderNumber) ||
                Guid.TryParse(key.OrderNumber, out _) || key.OrderNumber.Any(char.IsControl))
                continue;

            directory ??= new ManufacturerDirectory(db.Manufacturers.AsNoTracking().ToList());
            if (directory.Find(key.ManufacturerName)?.Id != row.ManufacturerId) continue;
            return new Pending(key.ManufacturerName, key.OrderNumber, type, row.RequestId, row.Attempts);
        }
        // Unresolved rows remain pending and cannot block later valid articles.
        return null;
    }

    // A replacement may have been queued while the previous request was in flight.
    public void Complete(string id) =>
        db.Database.ExecuteSql($"DELETE FROM PendingSuggestions WHERE RequestId = {id}");

    public void Retry(string id, long at) =>
        db.Database.ExecuteSql($"UPDATE PendingSuggestions SET Attempts = Attempts + 1, RetryAt = {at} WHERE RequestId = {id}");
}
