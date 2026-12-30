using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private static EtsFile ReadRevision(int second = 2306)
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-1_R-2" WriteFlag="Enabled" Links="GA-1 GA-2"/>
            """, second);
        return new(new EtsProjectReader().Read(stream), $"rev-{second}");
    }

    private static async Task<Guid> InsertRevision(ShesDbContext db, EtsFile file, bool legacy = false, bool historical = false)
    {
        var mappings = new System.Collections.Generic.List<EtsImportMapping>();
        var manufacturers = await db.Manufacturers.ToListAsync();
        var project = KnxProjectMapper.Map(file.Project, manufacturers, mappings: mappings);
        if (historical)
        {
            project.Number = file.Project.Id;
            var graph = KnxRevision.Stage(db, project, mappings);
            var manifest = System.Text.Json.JsonSerializer.Serialize(graph.Rows.ToDictionary(r => r.Key, r => r.Value.Stamp));
            project.KnxImports.Add(new KnxImportRun { ProjectId = project.Id, SourceName = file.Project.Name,
                Revision = 1, FileHash = file.Hash, Manifest = manifest, Summary = "legacy", FullImport = true });
            await using var old = new LegacyImportContext(db, file, mappings);
            await new ProjectRepository(NullLogger<ProjectRepository>.Instance, old).CreateAsync(project);
            return project.Id;
        }
        if (legacy) db.EtsImportMappings.AddRange(mappings);
        else KnxRevision.RecordInitial(db, project, file, true, mappings);
        await new ProjectRepository(NullLogger<ProjectRepository>.Instance, db).CreateAsync(project);
        return project.Id;
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("ETS-002")]
    public async Task ReimportPreservesEditedProjectNumber(string? incoming)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var id = await InsertRevision(db, ReadRevision());
        await db.Projects.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Number, "BV-001"));
        db.ChangeTracker.Clear();

        var next = ReadRevision(2400);
        var plan = await KnxReimport.PreviewAsync(db, id,
            new(next.Project with { ProjectNumber = incoming }, next.Hash));
        await plan.ApplyAsync(db);
        db.ChangeTracker.Clear();
        Assert.AreEqual("BV-001", (await db.Projects.SingleAsync(p => p.Id == id)).Number);
    }

    [TestMethod]
    [DataRow(DeviceType.DimmingActuator, DeviceTypeSource.Text, DeviceTypeConfidence.High, DeviceTypeStatus.Matched)]
    [DataRow(DeviceType.Unknown, DeviceTypeSource.None, DeviceTypeConfidence.None, DeviceTypeStatus.NoMatch)]
    public async Task ReimportPreservesPreviousRecognitionAndLeavesNewParticipantUnreviewed(
        DeviceType type, DeviceTypeSource source, DeviceTypeConfidence confidence, DeviceTypeStatus status)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var id = await InsertRevision(db, original);
        db.ChangeTracker.Clear();
        var existing = await db.Devices.AsTracking().SingleAsync();
        existing.Type = type;
        existing.TypeSource = source;
        existing.TypeConfidence = confidence;
        existing.TypeStatus = status;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var project = original.Project;
        var site = project.Installations.Single();
        var first = site.Devices.Single();
        var added = first with { Id = "D2", Number = 2, Objects = [], Channels = [] };
        var changed = project with
        {
            Products = [project.Products.Single() with { Name = "Jalousieaktor" }],
            Devices = [first, added],
            Installations = [site with { Devices = [first, added] }]
        };
        var plan = await KnxReimport.PreviewAsync(db, id, new(changed, "added-participant"));
        await plan.ApplyAsync(db);
        db.ChangeTracker.Clear();

        var saved = await db.Devices.SingleAsync(d => d.Id == existing.Id);
        Assert.AreEqual(type, saved.Type);
        Assert.AreEqual(source, saved.TypeSource);
        Assert.AreEqual(confidence, saved.TypeConfidence);
        Assert.AreEqual(status, saved.TypeStatus);
        var next = await db.KnxParticipants.Where(p => p.Number == 2).Select(p => p.Device).SingleAsync();
        Assert.AreNotEqual(existing.Id, next.Id);
        Assert.AreEqual(DeviceType.Unknown, next.Type);
        Assert.IsNull(next.TypeSource);
        Assert.IsNull(next.TypeConfidence);
        Assert.IsNull(next.TypeStatus);
    }

    [TestMethod]
    public async Task ReimportKeepsIdentityAndIsolatesProjects()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var id = await InsertRevision(db, original);
        var other = await InsertRevision(db, original with { Project = original.Project with { Name = "Other" } });
        var address = await db.KnxGroupAddresses.SingleAsync(a => a.Installation.ProjectId == id && a.Name == null);
        var same = await KnxReimport.PreviewAsync(db, id, original);
        Assert.IsTrue(same.Identical);
        Assert.IsFalse(same.CanApply);
        var next = ReadRevision(2400);
        var plan = await KnxReimport.PreviewAsync(db, id, next);
        Assert.AreEqual(1, plan.Changes.Count);
        Assert.AreEqual(2306, (await db.KnxGroupAddresses.AsNoTracking().SingleAsync(a => a.Id == address.Id)).Address.Value);
        await plan.ApplyAsync(db);
        Assert.AreEqual(2400, (await db.KnxGroupAddresses.SingleAsync(a => a.Id == address.Id)).Address.Value);
        Assert.AreEqual(2306, (await db.KnxGroupAddresses.SingleAsync(a => a.Installation.ProjectId == other && a.Name == null)).Address.Value);
        Assert.AreEqual(2, await db.KnxImportRuns.CountAsync(r => r.ProjectId == id));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.ApplyAsync(db));
    }

    [TestMethod]
    public async Task RetiredAddressesRemainRecoverable()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var id = await InsertRevision(db, original);
        var site = original.Project.Installations.Single();
        var device = site.Devices.Single();
        var obj = device.Objects.Single();
        var revision = site with
        {
            GroupAddresses = [site.GroupAddresses[0]],
            Devices = [device with { Objects = [obj with { Associations = [obj.Associations[0]] }] }]
        };
        var changed = new EtsFile(original.Project with { Installations = [revision] }, "missing");
        var plan = await KnxReimport.PreviewAsync(db, id, changed);
        Assert.AreEqual(2, plan.Changes.Count(x => x.Change == ImportChange.Missing));
        await plan.ApplyAsync(db);
        Assert.AreEqual(2, await db.KnxGroupAddresses.CountAsync());
        var restore = await KnxReimport.PreviewAsync(db, id, original);
        await restore.ApplyAsync(db);
        Assert.IsFalse((await KnxReimport.PreviewAsync(db, id, original)).Changes.Any(x => x.Change == ImportChange.Missing));
        Assert.AreEqual(2, await db.KnxGroupAddresses.CountAsync());
    }

    [TestMethod]
    public async Task ConflictsAndFailedWritesLeaveOriginalSnapshotIntact()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var id = await InsertRevision(db, file);
        foreach (var invalid in new[] {
            file.Project with { Id = "P-other" },
            file.Project with { Installations = [] },
            file.Project with { FullImport = false },
            file.Project with { Warnings = [new(EtsWarningCode.MissingObject, "O")] } })
        {
            var blocked = await KnxReimport.PreviewAsync(db, id, new(invalid, "other"));
            Assert.IsFalse(blocked.CanApply);
            Assert.IsTrue(blocked.Changes.Any(c => c.Change == ImportChange.Conflict));
        }
        var count = await db.EtsImportMappings.CountAsync();
        var update = ReadRevision(2400);
        var site = update.Project.Installations.Single();
        var first = site.Devices.Single();
        var added = first with { Id = "added", Number = 2 };
        var changed = update.Project with { Installations = [site with { Devices = [first, added] }] };
        var plan = await KnxReimport.PreviewAsync(db, id, update with { Project = changed });
        Assert.IsTrue(plan.CanApply);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER FailRevision BEFORE INSERT ON KnxImportRuns
            BEGIN SELECT RAISE(ABORT, 'rollback test'); END;
            """);
        await Assert.ThrowsExactlyAsync<DbUpdateException>(() => plan.ApplyAsync(db));
        Assert.AreEqual(1, await db.KnxImportRuns.CountAsync());
        Assert.AreEqual(count, await db.EtsImportMappings.CountAsync());
        Assert.AreEqual(1, await db.KnxParticipants.CountAsync());
        Assert.AreEqual(2306, (await db.KnxGroupAddresses.SingleAsync(a => a.Name == null)).Address.Value);
    }

    [TestMethod]
    public async Task LegacyLinkAndTopologyUpdatePreserveManualDeviceName()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        using var stream = FullArchive("Siemens");
        var original = new EtsFile(new EtsProjectReader().Read(stream), "one");
        var id = await InsertRevision(db, original, true);
        var initial = await KnxReimport.PreviewAsync(db, id, original);
        Assert.IsTrue(initial.Legacy);
        await initial.ApplyAsync(db);
        var local = await db.Devices.AsTracking().FirstAsync();
        local.Name = "Local";
        await db.SaveChangesAsync();
        var site = original.Project.Installations.Single();
        var devices = site.Devices.Select(d => d with { Name = "Changed" }).ToList();
        devices.Add(devices.First() with { Id = "New", Number = 40, AdditionalAddresses = [] });
        var next = new EtsFile(original.Project with { Installations = [site with { Devices = devices }] }, "two");
        var plan = await KnxReimport.PreviewAsync(db, id, next);
        Assert.IsTrue(plan.Changes.Any(c => c.Change == ImportChange.Preserved));
        await plan.ApplyAsync(db);
        Assert.AreEqual("Local", (await db.Devices.SingleAsync(d => d.Id == local.Id)).Name);
        Assert.AreEqual(3, await db.KnxParticipants.CountAsync());
        Assert.AreEqual(3, await db.Devices.CountAsync());
    }
}
