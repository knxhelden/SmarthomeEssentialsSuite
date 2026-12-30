using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task PersonalRuleSurvivesRestartAndOnlySuggestsInOtherProject(bool details)
    {
        var path = Path.GetTempFileName();
        try
        {
            var options = new DbContextOptionsBuilder<ShesDbContext>();
            ShesDbContext.Configure(options, new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = path, Pooling = false }.ToString());
            var file = ReadRevision();
            var product = file.Project.Products.Single() with { ManufacturerName = "Vendor", Name = "Dimmaktor" };
            file = file with { Project = file.Project with { Products = [product] } };
            await using (var first = new ShesDbContext(options.Options))
            {
                await first.Database.MigrateAsync();
                first.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Vendor" });
                await first.SaveChangesAsync();
                var project = await InsertRevision(first, file);
                var id = (await first.Devices.SingleAsync()).Id;
                var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, first);
                if (details) repository.ChangeDeviceType(id, DeviceType.Switch);
                else repository.ApplyDeviceTypes(project, [new(id, DeviceType.Unknown, null,
                    DeviceType.Switch, DeviceTypeSource.Manual, null)]);
            }

            await using var db = new ShesDbContext(options.Options);
            var other = await InsertRevision(db, file with { Project = file.Project with { Name = "Other" } });
            var service = new KnxDeviceTypeSuggestionService(db);
            var proposal = (await service.SuggestAsync(other)).Single().Recommendation;
            Assert.AreEqual(DeviceTypeSource.PersonalCatalog, proposal.Source);
            Assert.AreEqual(DeviceType.Switch, proposal.Type);
            Assert.AreEqual(DeviceTypeConfidence.High, proposal.Confidence);
            var device = await db.Devices.SingleAsync(d => d.ProjectId == other);
            Assert.AreEqual(DeviceType.Unknown, device.Type);
            var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
            repo.ChangeDeviceType(device.Id, DeviceType.Switch);
            repo.ChangeDeviceType(device.Id, DeviceType.Unknown);
            Assert.AreEqual(DeviceType.Switch, (await db.PersonalProductRules.SingleAsync()).Type);
            repo.ChangeDeviceType(device.Id, DeviceType.BinaryInput);
            Assert.IsNull((await db.PersonalProductRules.SingleAsync()).Type);
            var conflict = (await service.SuggestAsync(other)).Single().Recommendation;
            Assert.AreEqual(DeviceTypeStatus.Ambiguous, conflict.Status);
            Assert.AreEqual(DeviceType.BinaryInput, (await db.Devices.SingleAsync(d => d.Id == device.Id)).Type);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task UnchangedAutomaticAndFailedWritesDoNotTeachCatalog()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        db.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Vendor" });
        await db.SaveChangesAsync();
        var product = file.Project.Products.Single() with { ManufacturerName = "Vendor" };
        var project = await InsertRevision(db, file with { Project = file.Project with { Products = [product] } });
        var id = (await db.Devices.SingleAsync()).Id;
        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        repo.ApplyDeviceTypes(project, [new(id, DeviceType.Unknown, null, DeviceType.Switch,
            DeviceTypeSource.Text, DeviceTypeConfidence.High)]);
        repo.ChangeDeviceType(id, DeviceType.Switch);
        Assert.IsFalse(await db.PersonalProductRules.AnyAsync());
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TRIGGER fail_learning BEFORE INSERT ON PersonalProductRules
            BEGIN SELECT RAISE(ABORT, 'Simulated failure'); END;
            """);
        Assert.ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>(() => repo.ChangeDeviceType(id, DeviceType.BinaryInput));
        Assert.AreEqual(DeviceType.Switch, (await db.Devices.SingleAsync()).Type);
        Assert.IsFalse(await db.PersonalProductRules.AnyAsync());
    }

    [TestMethod]
    public void PersonalKeysOnlyRequireManufacturerAndOrderNumber()
    {
        var product = new KnxProductInfo { ManufacturerName = "M1", OrderNumber = "001" };
        var participant = new KnxParticipant();
        ProductKey? Key() => ProductKey.From(participant, product);
        var original = Key();
        Assert.IsNotNull(original);
        product.ManufacturerName = "M2";
        Assert.AreNotEqual(original, Key());
        product.ManufacturerName = "";
        Assert.IsNull(Key());
        product.ManufacturerName = "M1";
        product.OrderNumber = "1";
        Assert.AreNotEqual(original, Key());
        product.OrderNumber = " ";
        Assert.IsNull(Key());
        product.OrderNumber = " 001 ";
        product.ManufacturerName = " m1 ";
        product.Id = System.Guid.NewGuid();
        product.HardwareVersion = "2";
        product.HardwareProgramsJson = """
            [{"Id":"HP1","ApplicationIds":["A"]},{"Id":"HP2","ApplicationIds":["B"]}]
            """;
        Assert.AreEqual(original, Key());
        participant.ProgramKey = "HP2";
        participant.ApplicationIds = [System.Guid.NewGuid()];
        Assert.AreEqual(original, Key());
    }
}
