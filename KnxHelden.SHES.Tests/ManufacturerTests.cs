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
        var vendor = repo.ChangeManufacturer(device.Id, " Acme   GmbH ");
        Assert.AreEqual("Acme GmbH", vendor.Name);
        Assert.IsNull(vendor.KnxRefId);
        vendor.Aliases.Add("A Company");
        db.Update(vendor);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.AreEqual(vendor.Id, repo.ChangeManufacturer(device.Id, "a  COMPANY").Id);
        Assert.IsNull(repo.ChangeManufacturer(device.Id, "  "));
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
        Manufacturer[] owners = [new() { Name = " ACME ", KnxRefId = "M-0001" },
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
        foreach (var name in new[] { "Old name", "Siemens", "M-0001" })
            project.KnxProducts.Add(new KnxProductInfo { ExternalId = name, ManufacturerRefId = "M-0001", ManufacturerName = name });
        db.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();
        var vendor = await db.Manufacturers.SingleAsync(m => m.Id == id);
        Assert.AreEqual("Local", vendor.Name);
        Assert.AreEqual("M-0001", vendor.KnxRefId);
        Assert.AreEqual("Old name", vendor.Aliases.Single());
    }
}
