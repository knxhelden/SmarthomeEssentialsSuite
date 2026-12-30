using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async Task OfficialCatalogImportsManufacturersOnce()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        using var temp = new TemporaryCatalog();
        temp.Publish(OfficialCatalog.Baseline.Version + 1, OfficialCatalogFormatTests.Read("products"), OfficialCatalogFormatTests.Read("recognition-rules"));
        var catalog = temp.Store.Snapshot();
        Assert.IsNotEmpty(catalog.Products);
        catalog.ImportManufacturers(db);
        var count = await db.Manufacturers.CountAsync();
        catalog.ImportManufacturers(db);
        Assert.AreEqual(count, await db.Manufacturers.CountAsync());
        var directory = new ManufacturerDirectory(await db.Manufacturers.ToListAsync());
        Assert.IsNotNull(directory.Find("Standalone AG"));
        Assert.AreSame(directory.Find("Demo GmbH"), directory.Find("Demo"));
        Assert.IsTrue(catalog.Products.Keys.All(k => directory.Find(k.ManufacturerName) != null));
    }

    [TestMethod]
    public async Task RepeatedImportsAndManualDevicesShareCanonicalManufacturer()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Number = "1", Name = "Manual" };
        var device = new Device { Name = "Sensor" };
        var building = new Building { Name = "House" };
        building.Children.Add(device);
        project.Items.Add(building);
        db.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var vendor = new Manufacturer { Name = "Acme GmbH", Aliases = ["A Company"] };
        db.Add(vendor);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        repo.ChangeManufacturer(device.Id, vendor.Id);
        repo.ChangeOrderNumber(device.Id, "001-A");
        Assert.Throws<DbUpdateConcurrencyException>(() => repo.ChangeManufacturer(device.Id, Guid.NewGuid()));
        Assert.AreEqual("001-A", (await db.Devices.SingleAsync()).OrderNumber);
        Assert.AreEqual(vendor.Id, (await db.Devices.SingleAsync()).ManufacturerId);

        using var archive = FullArchive("A company");
        var source = new EtsProjectReader().Read(archive);
        for (int i = 0; i < 2; i++)
        {
            var mapped = KnxProjectMapper.Map(source with { Id = $"P{i}", Name = $"Import{i}" },
                await db.Manufacturers.ToListAsync());
            db.Add(mapped);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        Assert.AreEqual(3, await db.Manufacturers.CountAsync());
        Assert.IsTrue(await db.Devices.AllAsync(d => d.ManufacturerId == vendor.Id));
    }

    [TestMethod]
    [DataRow("Acme", EtsWarningCode.AmbiguousManufacturer)]
    [DataRow(" ", EtsWarningCode.MissingManufacturer)]
    [DataRow("M-0001", EtsWarningCode.MissingManufacturer)]
    public void AmbiguousOrMissingNamesNeverFallBackToLegacyReference(string value, EtsWarningCode code)
    {
        using var archive = FullArchive("Acme");
        var source = new EtsProjectReader().Read(archive);
        var warnings = new List<EtsWarning>();
        Manufacturer[] owners = [new() { Name = " ACME " },
            new() { Name = "Other", Aliases = ["Acme"] }];
        var mapped = KnxProjectMapper.Map(source with
        {
            Products = [source.Products.Single() with { ManufacturerName = value }]
        }, owners, warnings);
        Assert.IsTrue(warnings.Any(w => w.Code == code));
        Assert.IsTrue(mapped.KnxInstallations.Single().Participants.All(p => p.Device.ManufacturerId == null));
        Assert.IsFalse(new ManufacturerDirectory(owners).CanUse(owners[0].Id, value));
    }

    [TestMethod]
    public async Task MigrationPreservesLocalIdAndOnlyAdoptsUncontestedNames()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261229183000_NormalizeBusTypes");
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Manufacturers (Id, Name, KnxRefId) VALUES ({id}, 'Local', 'M-0001')");
        var project = new Project { Name = "Old", Number = "P" };
        db.Add(project);
        await db.SaveChangesAsync();
        foreach (var name in new[] { "Old name", "Siemens", "M-0001" })
            await db.Database.ExecuteSqlAsync($"INSERT INTO KnxProducts (Id,ProjectId,ExternalId,ManufacturerRefId,ManufacturerName) VALUES ({Guid.NewGuid()},{project.Id},{name},'M-0001',{name})");
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();
        var vendor = await db.Manufacturers.SingleAsync(m => m.Id == id);
        Assert.AreEqual("Local", vendor.Name);
        Assert.AreEqual("Old name", vendor.Aliases.Single());
    }
}
