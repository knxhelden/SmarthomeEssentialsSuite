using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities.Knx;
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

    private static async Task<Guid> InsertRevision(ShesDbContext db, EtsFile file, bool legacy = false)
    {
        var project = KnxProjectMapper.Map(file.Project, await db.Manufacturers.ToListAsync());
        if (!legacy) KnxRevision.RecordInitial(db, project, file, true);
        await new ProjectRepository(NullLogger<ProjectRepository>.Instance, db).CreateAsync(project);
        return project.Id;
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
    public async Task RetiredBindingsRemainRecoverableAndDoNotGenerateSignals()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var id = await InsertRevision(db, original);
        var view = await KnxExplorer.LoadAsync(db, id, k => k);
        var function = view.Items.Single(i => i.Function != null).Function!;
        function.Status = FunctionStatus.Confirmed;
        function.Bindings.First().IsTarget = true;
        await view.Functions.SaveAsync(db, function);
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
        var after = await KnxExplorer.LoadAsync(db, id, k => k);
        Assert.AreEqual(1, after.SignalCount);
        Assert.AreEqual(1, after.Items.Count(i => i.Kind == "Address"));
        Assert.AreEqual(FunctionStatus.Draft, after.Items.Single(i => i.Function != null).Function!.Status);
        Assert.AreEqual(2, await db.Set<KnxSignalBinding>().CountAsync());
        var restore = await KnxReimport.PreviewAsync(db, id, original);
        await restore.ApplyAsync(db);
        Assert.AreEqual(2, (await KnxExplorer.LoadAsync(db, id, k => k)).SignalCount);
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
        var plan = await KnxReimport.PreviewAsync(db, id, ReadRevision(2400));
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER FailRevision BEFORE INSERT ON KnxImportRuns
            BEGIN SELECT RAISE(ABORT, 'rollback test'); END;
            """);
        await Assert.ThrowsExactlyAsync<DbUpdateException>(() => plan.ApplyAsync(db));
        Assert.AreEqual(1, await db.KnxImportRuns.CountAsync());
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
