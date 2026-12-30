using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private static EtsComObject Port(int number, string function, bool transmit = false, string? channel = "CH") =>
        new($"O-{number}", number, channel, null, function, null, true, null, !transmit, transmit, null, null, [], []);

    private static EtsFile DetectionFixture(string? name, params EtsComObject[] ports)
    {
        var file = ReadRevision();
        var project = file.Project;
        var site = project.Installations.Single();
        var device = site.Devices.Single() with
        {
            Objects = ports,
            Channels = [new("CH", "A", "1"), new("CH2", "B", "2")]
        };
        var product = project.Products.Single() with
        {
            Name = name, ManufacturerName = "Demo GmbH", OrderNumber = "001", Hardware = null, CatalogItems = []
        };
        return file with { Project = project with
        {
            Products = [product], Applications = [], Devices = [device],
            Installations = [site with { Devices = [device] }]
        } };
    }

    [TestMethod]
    [DataRow("Schalten", "Dimmen", true, true, DeviceType.Switch)]
    [DataRow("Switching", "Relative dimming", false, false, DeviceType.DimmingActuator)]
    [DataRow("Dimmen", "Helligkeitswert", false, false, DeviceType.DimmingActuator)]
    [DataRow("Auf/Ab", "Stopp", false, false, DeviceType.BlindActuator)]
    [DataRow("Stellgröße", "Status Ventilstellung", false, true, DeviceType.HeatingActuator)]
    [DataRow("Schalten", "Dimmen", true, false, DeviceType.Unknown)]
    [DataRow("Status Schalten", "Dimmen", true, true, DeviceType.Unknown)]
    public async Task StoredChannelsSuggestWithoutSaving(string first, string second, bool sendsFirst,
        bool sendsSecond, DeviceType expected)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        using var catalog = new TemporaryCatalog();
        var id = await InsertRevision(db, DetectionFixture(null, Port(1, first, sendsFirst), Port(2, second, sendsSecond)));
        db.ChangeTracker.Clear();
        var device = await db.Devices.SingleAsync();
        Assert.IsNull(device.TypeStatus);
        await db.Database.ExecuteSqlRawAsync("PRAGMA query_only = ON");
        var service = new KnxDeviceTypeSuggestionService(db) { Catalog = catalog.Store };
        var result = (await service.SuggestAsync(id, [device.Id])).Single().Recommendation;
        Assert.AreEqual(expected, result.Type);
        Assert.AreEqual(expected == DeviceType.Unknown ? DeviceTypeSource.None : DeviceTypeSource.CommunicationObjects, result.Source);
        Assert.IsNull((await db.Devices.SingleAsync()).TypeStatus);
    }

    [TestMethod]
    public void RequiresDistinctObjectsOnOneChannelAndConsistentDirections()
    {
        var resolver = new KnxDeviceTypeResolver();
        var channel = Guid.NewGuid();
        var dim = new ObjectEvidence(channel, "Dimmen", null, true, true, false);
        var on = dim with { Function = "Schalten" };
        DeviceTypeResolution Check(params ObjectEvidence[] ports) =>
            resolver.Resolve(new(null, null, [], new Dictionary<string, EtsApplication>()) { Objects = ports });
        Assert.AreEqual(DeviceTypeStatus.NoMatch, Check(dim).Status);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, Check(dim, on with { Channel = Guid.NewGuid() }).Status);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, Check(dim, on with { Communication = false }).Status);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, Check(dim, on with { Transmit = true }).Status);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, Check(dim, on with { Write = null }).Status);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, Check(dim with { Channel = null }, on with { Channel = null }).Status);
        var second = Guid.NewGuid();
        var conflict = Check(dim, on, on with { Channel = second, Function = "Up/down" },
            on with { Channel = second, Function = "Stop" });
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, conflict.Status);
        Assert.AreEqual(DeviceType.Unknown, conflict.Type);
        Assert.AreEqual(DeviceTypeSource.CommunicationObjects, conflict.Source);
    }

    [TestMethod]
    public async Task ProductAndTextRulesTakePrecedenceAndPersonalConflictBlocksObjectMatch()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        using var catalog = new TemporaryCatalog();
        db.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Demo GmbH" });
        await db.SaveChangesAsync();
        var id = await InsertRevision(db, DetectionFixture("Rauchwarnmelder", Port(1, "Schalten"), Port(2, "Dimmen")));
        var service = new KnxDeviceTypeSuggestionService(db) { Catalog = catalog.Store };
        async Task<DeviceTypeResolution> Detect() => (await service.SuggestAsync(id)).Single().Recommendation;
        Assert.AreEqual(DeviceType.SmokeAlarm, (await Detect()).Type);
        catalog.Publish(OfficialCatalog.Baseline.Version + 1, OfficialCatalogFormatTests.Read("products"), OfficialCatalogFormatTests.Read("recognition-rules"));
        Assert.AreEqual(DeviceTypeSource.OfficialCatalog, (await Detect()).Source);
        var personal = new PersonalCatalog(db);
        var entry = new CatalogEntry("Demo GmbH", "001", DeviceType.BinaryInput);
        personal.Apply([new(null, entry)]);
        Assert.AreEqual(DeviceType.BinaryInput, (await Detect()).Type);
        personal.Apply([new(entry, entry with { Type = null })]);
        var conflict = await Detect();
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, conflict.Status);
        Assert.AreEqual(DeviceTypeSource.PersonalCatalog, conflict.Source);
    }
}
