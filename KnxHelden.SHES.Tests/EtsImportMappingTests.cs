using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private const string BeforeMappings = "20261230112000_SuggestionContractV2";

    [TestMethod]
    public async Task MappingUpgradePreservesGraphAndRunsOnlyOnce()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync(BeforeMappings);
        var file = FunctionFile("GA-1");
        var id = await InsertRevision(db, file, historical: true);
        using var archive = FullArchive("Siemens");
        var topology = await InsertRevision(db, new EtsFile(new EtsProjectReader().Read(archive), "topology"), historical: true);
        var room = await db.Rooms.SingleAsync();
        var function = await db.BuildingFunctions.SingleAsync(f => f.ExternalId == "F1");
        var original = await db.KnxImportRuns.SingleAsync(r => r.ProjectId == id);
        await db.Database.MigrateAsync();
        var mappings = await db.EtsImportMappings.ToListAsync();
        Assert.AreEqual(file.Project.Id, mappings.Single(m => m.ProjectId == id && m.EntityType == "Project").ExternalId);
        Assert.AreEqual(room.EtsSpaceKey, mappings.Single(m => m.EntityId == room.Id).ExternalId);
        Assert.AreEqual("F1", mappings.Single(m => m.EntityId == function.Id).ExternalId);
        foreach (var type in new[] { "Site", "FunctionType", "Range", "Address" })
            Assert.IsTrue(mappings.Any(m => m.ProjectId == id && m.EntityType == type), type);
        foreach (var type in new[] { "Product", "Application", "Area", "Line", "Segment", "Participant", "Channel" })
            Assert.IsTrue(mappings.Any(m => m.ProjectId == topology && m.EntityType == type), type);
        Assert.AreEqual(room.Id, (await db.BuildingFunctions.SingleAsync(f => f.Id == function.Id)).LocationId);
        Assert.AreEqual(original.Manifest, (await db.KnxImportRuns.SingleAsync(r => r.ProjectId == id)).Manifest);
        await db.Database.MigrateAsync();
        CollectionAssert.AreEquivalent(mappings.Select(m => m.Id).ToArray(), await db.EtsImportMappings.Select(m => m.Id).ToArrayAsync());
    }

    [TestMethod]
    public async Task AmbiguousUpgradeRollsBackAndCanBeRetried()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync(BeforeMappings);
        await InsertRevision(db, ReadRevision(), historical: true);
        var obj = await db.KnxComObjects.SingleAsync();
        var duplicate = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO KnxComObjects (Id, InstallationId, ParticipantId, ExternalId, Number)
            VALUES ({duplicate}, {obj.InstallationId}, {obj.ParticipantId}, {obj.ExternalId}, 44)
            """);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync());
        Assert.Contains("Ambiguous ETS mapping: Object", error.Message);
        Assert.AreEqual(0, await db.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM sqlite_master WHERE name='EtsImportMapping'").SingleAsync());
        Assert.AreEqual(2, await db.KnxComObjects.CountAsync());
        await db.KnxComObjects.Where(o => o.Id == duplicate).ExecuteUpdateAsync(s => s.SetProperty(o => o.ExternalId, "corrected"));
        await db.Database.MigrateAsync();
        Assert.AreEqual(2, await db.EtsImportMappings.CountAsync(m => m.EntityType == "Object"));
    }

    [TestMethod]
    public async Task ReimportUsesIndependentDeviceScopesAndPreservesMappingIds()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var id = await InsertRevision(db, file);
        var other = await InsertRevision(db, file with { Project = file.Project with { Name = "Other" } });
        var before = await db.EtsImportMappings.SingleAsync(m => m.ProjectId == id && m.EntityType == "Object");
        var site = file.Project.Installations.Single();
        var first = site.Devices.Single();
        var second = first with { Id = "D2", Number = 2 };
        var updated = file.Project with { Devices = [first, second], Installations = [site with { Devices = [first, second] }] };
        var plan = await KnxReimport.PreviewAsync(db, id, new(updated, "new-device"));
        Assert.AreEqual(2, await db.EtsImportMappings.CountAsync(m => m.EntityType == "Object"));
        await plan.ApplyAsync(db);
        var rows = await db.EtsImportMappings.Where(m => m.ProjectId == id && m.EntityType == "Object").ToArrayAsync();
        Assert.HasCount(2, rows);
        Assert.AreEqual(2, rows.Select(m => m.ParentId).Distinct().Count());
        Assert.IsTrue(rows.All(m => m.ExternalId == before.ExternalId));
        Assert.AreEqual(before.Id, rows.Single(m => m.EntityId == before.EntityId).Id);
        Assert.AreEqual(1, await db.EtsImportMappings.CountAsync(m => m.ProjectId == other && m.EntityType == "Object"));
        Assert.AreEqual(1, await db.EtsImportMappings.CountAsync(m => m.ProjectId == id && m.EntityType == "Project"));
    }

    [TestMethod]
    public async Task FallbackKeysTrackUpdatesAndPhysicalDeletion()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync("20261230133125_EtsImportMappings");
        await InsertRevision(db, ReadRevision(), historical: true);
        var participant = await db.KnxParticipants.SingleAsync();
        var rows = db.EtsImportMappings.Where(m => m.EntityId == participant.Id);
        var original = await rows.SingleAsync();
        await db.KnxParticipants.ExecuteUpdateAsync(s => s.SetProperty(p => p.ExternalId, (string?)null)
            .SetProperty(p => p.UniqueId, "unique").SetProperty(p => p.Puid, "puid"));
        var fallback = await rows.SingleAsync();
        Assert.AreEqual(original.Id, fallback.Id);
        Assert.AreEqual("UniqueId", fallback.KeyKind);
        Assert.AreEqual("unique", fallback.ExternalId);
        await db.KnxParticipants.ExecuteUpdateAsync(s => s.SetProperty(p => p.UniqueId, (string?)null));
        Assert.AreEqual("Puid", (await rows.SingleAsync()).KeyKind);
        await db.KnxParticipants.ExecuteUpdateAsync(s => s.SetProperty(p => p.Puid, (string?)null));
        Assert.IsFalse(await rows.AnyAsync());
        await db.KnxComObjects.ExecuteDeleteAsync();
        Assert.IsFalse(await db.EtsImportMappings.AnyAsync(m => m.EntityType == "Object"));
    }

    [TestMethod]
    public async Task MappingDeletionNeverDeletesProjectDataAndProjectDeletionCleansUp()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var id = await InsertRevision(db, ReadRevision());
        var other = await InsertRevision(db, FunctionFile("GA-1"));
        db.ChangeTracker.Clear();
        var device = await db.Devices.SingleAsync();
        var links = await db.KnxAssociations.CountAsync();
        await db.EtsImportMappings.Where(m => m.ProjectId == id).ExecuteDeleteAsync();
        Assert.AreEqual(device.Id, (await db.Devices.SingleAsync()).Id);
        Assert.AreEqual(links, await db.KnxAssociations.CountAsync());
        Assert.IsTrue(await db.EtsImportMappings.AnyAsync(m => m.ProjectId == other));
        await db.Projects.Where(p => p.Id == other).ExecuteDeleteAsync();
        Assert.IsFalse(await db.EtsImportMappings.AnyAsync());
        Assert.AreEqual(id, (await db.Projects.SingleAsync()).Id);
        db.Projects.Add(new Project { Name = "Manual", Number = "P-0001" });
        await db.SaveChangesAsync();
        Assert.IsFalse(await db.EtsImportMappings.AnyAsync());
    }
}
