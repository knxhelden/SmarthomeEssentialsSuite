using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async Task ReimportMigratedProjectKeepsIdsAndWritesOnlyLocalManifestKeys()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync(BeforeMappings);
        var original = ReadRevision();
        var id = await InsertRevision(db, original, historical: true);
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();
        var mappings = await db.EtsImportMappings.AsNoTracking().ToListAsync();
        var graph = await KnxRevision.Existing(db, id, mappings);
        // Earlier manifests indexed the stamps by the resolved source path.
        var legacy = System.Text.Json.JsonSerializer.Serialize(graph.Rows.ToDictionary(r => r.Key, r => r.Value.Stamp));
        Assert.IsTrue(legacy.Contains("O-1_R-2"));
        await db.KnxImportRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.Manifest, legacy));
        var participant = await db.KnxParticipants.AsNoTracking().SingleAsync();
        var updated = ReadRevision(2400);
        var preview = await KnxReimport.PreviewAsync(db, id, updated);
        Assert.IsTrue(preview.CanApply);
        await preview.ApplyAsync(db);
        var latest = await db.KnxImportRuns.SingleAsync(r => r.Revision == 2);
        Assert.IsFalse(latest.Manifest.Contains("O-1_R-2"));
        Assert.AreEqual(participant.Id, (await db.KnxParticipants.SingleAsync()).Id);
        Assert.AreEqual(mappings.Count, await db.EtsImportMappings.CountAsync());
        Assert.IsTrue((await KnxReimport.PreviewAsync(db, id, updated)).Identical);
    }

    [TestMethod]
    [DataRow("Project")]
    [DataRow("Object")]
    [DataRow("Address")]
    public async Task InvalidMappingsBlockIdenticalFilesAndStalePreviews(string type)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var id = await InsertRevision(db, original);
        var pending = await KnxReimport.PreviewAsync(db, id, ReadRevision(2400));
        Assert.IsTrue(pending.CanApply);
        var rows = db.EtsImportMappings.Where(m => m.EntityType == type);
        if (type == "Object")
            await rows.ExecuteUpdateAsync(s => s.SetProperty(m => m.ExternalId, "wrong"));
        else await rows.ExecuteDeleteAsync();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => pending.ApplyAsync(db));
        await db.Database.ExecuteSqlRawAsync("PRAGMA query_only=ON");
        var plan = await KnxReimport.PreviewAsync(db, id, original);
        Assert.IsTrue(plan.MappingInvalid);
        Assert.IsFalse(plan.Identical);
        Assert.IsFalse(plan.CanApply);
        Assert.HasCount(1, plan.Changes);
        Assert.AreEqual(1, await db.KnxImportRuns.CountAsync());
        Assert.IsFalse(db.ChangeTracker.HasChanges());
    }

    [TestMethod]
    public async Task LocalRevisionSurvivesRenameMoveAndAddressChangeAndRejectsReplacement()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var site = original.Project.Installations.Single();
        EtsFile File(bool moved, string unique)
        {
            var device = site.Devices.Single() with { Id = "device-key", UniqueId = unique,
                Name = moved ? "New" : "Old", Number = moved ? 8 : 1 };
            var rooms = new[] { new EtsSpace("room-key-one", SpaceKind.Room, "One", [], moved ? [] : [device.Id]),
                new EtsSpace("room-key-two", SpaceKind.Room, "Two", [], moved ? [device.Id] : []) };
            return new(original.Project with { Devices = [device], Spaces = rooms,
                Installations = [site with { Devices = [device], Spaces = rooms }] }, moved + unique);
        }

        var id = await InsertRevision(db, File(false, "unique-key"));
        var before = await db.KnxParticipants.AsNoTracking().SingleAsync();
        var update = File(true, "unique-key");
        var plan = await KnxReimport.PreviewAsync(db, id, update);
        await plan.ApplyAsync(db);
        var after = await db.KnxParticipants.Include(p => p.Device).ThenInclude(d => d.Parent).SingleAsync();
        Assert.AreEqual(before.Id, after.Id);
        Assert.AreEqual(before.DeviceId, after.DeviceId);
        Assert.AreEqual("New", after.Device.Name);
        Assert.AreEqual("Two", after.Device.Parent.Name);
        Assert.AreEqual(8, after.Number);
        Assert.IsNull(after.ExternalId);
        Assert.IsNull(after.UniqueId);
        var product = await db.KnxProducts.SingleAsync();
        Assert.AreEqual(product.Id.ToString(), after.ProductRefId);
        Assert.IsFalse(product.HardwareProgramsJson.Contains("HP2"));
        Assert.IsFalse(product.HardwareProgramsJson.Contains("A2"));
        foreach (var run in await db.KnxImportRuns.ToListAsync())
        {
            Assert.AreEqual(id.ToString(), run.SourceId);
            foreach (var key in new[] { "device-key", "unique-key", "room-key", "P-0001", "O-1_R-2", "GA-1" })
                Assert.IsFalse(run.Manifest.Contains(key), key);
        }
        var same = await KnxReimport.PreviewAsync(db, id, update with { Hash = "repacked" });
        Assert.IsEmpty(same.Changes);
        var replacement = await KnxReimport.PreviewAsync(db, id, File(true, "changed-key"));
        Assert.IsFalse(replacement.CanApply);
        Assert.AreEqual(2, await db.KnxImportRuns.CountAsync());
    }
}
