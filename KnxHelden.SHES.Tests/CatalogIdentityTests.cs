using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class CatalogIdentityTests
{
    [TestMethod]
    public async Task BackupResolvesAliasAcrossIndependentDatabases()
    {
        await using var a = await DatabaseTests.OpenDatabaseAsync();
        await using var b = await DatabaseTests.OpenDatabaseAsync();
        await a.Database.MigrateAsync();
        await b.Database.MigrateAsync();
        var first = new PersonalCatalog(a);
        first.Apply([new(null, new("Example Ltd", "001.A /#-2", DeviceType.Switch))]);
        var json = first.Export();
        var original = await a.PersonalProductRules.SingleAsync();
        Assert.DoesNotContain(original.ManufacturerId.ToString(), json);
        Assert.DoesNotContain("manufacturerId", json);
        var owner = new Manufacturer { Name = "Example", Aliases = ["Example LTD"] };
        b.Add(owner);
        await b.SaveChangesAsync();
        var second = new PersonalCatalog(b);
        second.Apply(second.Preview(json));
        Assert.AreNotEqual(original.ManufacturerId, owner.Id);
        Assert.AreEqual(owner.Id, (await b.PersonalProductRules.SingleAsync()).ManufacturerId);
        Assert.AreEqual(new CatalogEntry("Example", "001.A /#-2", DeviceType.Switch), second.Read().Single());
        Assert.IsEmpty(second.Preview(json));
        Assert.Throws<JsonException>(() => second.Preview(json.Replace("Example Ltd", "M-0001")));
        Assert.Throws<JsonException>(() => second.Preview(json.Replace("Example Ltd", owner.Id.ToString())));
    }

    [TestMethod]
    public async Task ReviewOldRulesAndQueueTogetherAndRollbackOnFailure()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync("20261230101758_ManufacturerAliases");
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE Manufacturers SET KnxRefId='M-0001' WHERE Name='MDT';
            INSERT INTO PersonalProductRules VALUES ('M-0001','001',8),('M-0002','001',8),
                ('M-0001','2',8),('M-0002','2',6),('M-0001','3',8);
            DELETE FROM PendingSuggestions WHERE OrderNumber='3';
            """);
        await db.Database.MigrateAsync();
        var migration = new CatalogMigration(db);
        var queue = new ProductSuggestionQueue(db);
        Assert.Throws<UnresolvedManufacturerException>(() => migration.Preview());
        Assert.IsNull(queue.Next(0));
        Assert.IsTrue(migration.Required);
        var corrections = new Dictionary<string,string> { ["Review-2"] = "mdt" };
        var plan = migration.Preview(corrections);
        Assert.HasCount(3, plan);
        Assert.IsNull(plan.Single(p => p.Entry.OrderNumber == "2").Entry.Type);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TRIGGER fail_conversion BEFORE INSERT ON PersonalProductRules
            WHEN NEW.OrderNumber='3' BEGIN SELECT RAISE(ABORT, 'fail'); END;
            """);
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => migration.Apply(plan, corrections));
        Assert.IsTrue(migration.Required);
        Assert.IsFalse(await db.PersonalProductRules.AnyAsync());
        Assert.IsNull(queue.Next(0));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_conversion");
        migration.Apply(plan, corrections);
        Assert.IsFalse(migration.Required);
        Assert.AreEqual(3, await db.PersonalProductRules.CountAsync());
        var pending = queue.Next(0)!;
        Assert.AreEqual("MDT", pending.ManufacturerName);
        Assert.AreEqual("001", pending.OrderNumber);
        queue.Complete(pending.RequestId);
        Assert.IsNull(queue.Next(0));
    }

    [TestMethod]
    public async Task OldBackupNeedsExplicitResolutionAndLeavesNoExternalId()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        const string backup = """
            {"PersonalCatalogVersion":2,"Rules":[
              {"ManufacturerId":"M-0001","OrderNumber":"001","Type":"Switch"}]}
            """;
        Assert.Throws<UnresolvedManufacturerException>(() => catalog.Preview(backup));
        Assert.IsEmpty(catalog.Read());
        catalog.Apply(catalog.Preview(backup, new Dictionary<string,string> { ["M-0001"] = "Acme" }));
        Assert.DoesNotContain("M-0001", catalog.Export());
        Assert.AreEqual("Acme", catalog.Read().Single().ManufacturerName);
    }
}
