using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    [DataRow(DeviceType.Unknown)]
    [DataRow(DeviceType.BinaryInput)]
    public async Task WizardCorrectionsSurviveReimportAndRepeatedDetection(DeviceType choice)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        db.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Demo GmbH" });
        await db.SaveChangesAsync();
        var file = ReadRevision();
        var source = file.Project;
        var site = source.Installations.Single();
        var first = site.Devices.Single();
        var second = first with { Id = "D2", Number = 2, Objects = [], Channels = [] };
        var project = source with
        {
            Products = [source.Products.Single() with { ManufacturerName = "Demo GmbH", Name = "Dimmaktor" }],
            Devices = [first, second],
            Installations = [site with { Devices = [first, second] }]
        };
        var id = await InsertRevision(db, file with { Project = project });
        db.ChangeTracker.Clear();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var assignedId = await db.KnxParticipants.Where(p => p.Number == second.Number)
            .Select(p => p.DeviceId).SingleAsync();
        repository.ChangeDeviceType(assignedId, DeviceType.Switch);

        async Task<DeviceTypePreparation> Reopen()
        {
            db.ChangeTracker.Clear();
            var room = new ObservableProjectItem(new Room { ProjectId = id });
            foreach (var device in await db.Devices.AsNoTracking().Where(d => d.ProjectId == id)
                .OrderBy(d => d.Id == assignedId).ToListAsync())
                room.Children.Add(new ObservableProjectItem(device));
            return new(id, new StructureSelection(room));
        }

        async Task<DeviceMappingReview> Detect(DeviceTypePreparation preparation)
        {
            var scope = DeviceTypePreparation.Filter(preparation.Collect(), includeAssigned: true);
            var run = new DeviceMappingRun();
            await run.StartAsync(scope.Selected, (ids, token) =>
                new KnxDeviceTypeSuggestionService(db).SuggestAsync(id, ids, token));
            return new(run.Results, t => t.ToString(), key => key);
        }

        var preparation = await Reopen();
        var open = DeviceTypePreparation.Filter(preparation.Collect()).Selected.Single();
        var review = await Detect(preparation);
        var automatic = review.ClearMatches.Single();
        Assert.AreEqual(open.Id, automatic.Device.Id);
        // The second device already taught the catalog this manufacturer and order number.
        Assert.AreEqual(DeviceTypeSource.PersonalCatalog, automatic.Comparison.Proposal.Source);
        Assert.AreEqual(DeviceType.Switch, automatic.Target.Type);
        automatic.Target = automatic.Options.Single(o => o.Type == DeviceType.SmokeAlarm);
        Assert.AreEqual(DeviceType.Unknown, (await Reopen()).Collect().Single(d => d.Id == open.Id).CurrentType);

        review.BeginRework();
        var manual = review.Rework!.Single();
        Assert.AreEqual(DeviceType.Switch, manual.Target.Type);
        manual.Target = manual.Options.Single(o => o.Type == choice);
        Assert.AreEqual(2, review.PendingCount);
        Assert.AreEqual(DeviceType.Switch, (await db.PersonalProductRules.SingleAsync()).Type);
        Assert.AreEqual(DeviceType.Switch, (await Reopen()).Collect().Single(d => d.Id == assignedId).CurrentType);

        // Fail the second write after the first one has succeeded inside the transaction.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TRIGGER fail_second BEFORE UPDATE OF Type ON Devices
            WHEN OLD.TypeSource IS NOT NULL
            BEGIN SELECT RAISE(ABORT, 'Simulated write failure'); END;
            """);
        Assert.ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>(() => preparation.ApplySelected(repository, review));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_second");
        Assert.AreEqual(DeviceType.Switch, (await db.PersonalProductRules.SingleAsync()).Type);
        CollectionAssert.AreEqual(new[] { DeviceType.Unknown, DeviceType.Switch },
            preparation.Selection.Devices.Select(d => d.Device.Type).ToArray());
        CollectionAssert.AreEqual(new[] { DeviceType.Unknown, DeviceType.Switch },
            (await Reopen()).Collect().Select(d => d.CurrentType).ToArray());

        preparation.ApplySelected(repository, review);
        Assert.IsNull((await db.PersonalProductRules.SingleAsync()).Type);
        var expected = review.Rows.ToDictionary(r => r.Device.Id, r => r.Target.Type);
        foreach (var row in preparation.Selection.Devices)
            Assert.AreEqual(expected[row.Item.Id], row.Device.Type);

        var changed = project with { Products = [project.Products.Single() with { Name = "Jalousieaktor" }] };
        var plan = await KnxReimport.PreviewAsync(db, id, new(changed, "changed-product"));
        await plan.ApplyAsync(db);
        var reopened = await Reopen();
        Assert.IsEmpty(DeviceTypePreparation.Filter(reopened.Collect()).Selected);
        var repeated = await Detect(reopened);
        repeated.BeginRework();
        Assert.HasCount(2, repeated.Rework!);
        foreach (var row in repeated.Rework!)
        {
            Assert.IsTrue(row.Device.IsManual);
            Assert.AreEqual(expected[row.Device.Id], row.Target.Type);
        }
        Assert.AreEqual(0, repeated.PendingCount);
    }
}
