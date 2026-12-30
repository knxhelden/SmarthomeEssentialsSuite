#nullable enable
using System.Linq;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Data;

public sealed class ProductSuggestionQueue(ShesDbContext db)
{
    public record Pending(string ManufacturerName, string OrderNumber, int Type, string RequestId, int Attempts);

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

    public Pending? Next(long now) => db.Database.SqlQuery<Pending>($"""
        SELECT m.Name AS ManufacturerName, p.OrderNumber, r.Type, p.RequestId, p.Attempts
        FROM PendingSuggestions p JOIN PersonalProductRules r USING (ManufacturerId, OrderNumber)
        JOIN Manufacturers m ON m.Id = p.ManufacturerId
        WHERE EXISTS (SELECT 1 FROM ProductSharing) AND p.RetryAt <= {now} AND r.Type > 0
        ORDER BY p.RetryAt, p.rowid LIMIT 1
        """).AsEnumerable().FirstOrDefault();

    // A replacement may have been queued while the previous request was in flight.
    public void Complete(string id) =>
        db.Database.ExecuteSql($"DELETE FROM PendingSuggestions WHERE RequestId = {id}");

    public void Retry(string id, long at) =>
        db.Database.ExecuteSql($"UPDATE PendingSuggestions SET Attempts = Attempts + 1, RetryAt = {at} WHERE RequestId = {id}");
}
