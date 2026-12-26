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
    [TestMethod]
    [DataRow("Dimmaktor", null, null, false, DeviceType.DimmingActuator)]
    [DataRow(null, "Rauchwarnmelder", null, false, DeviceType.SmokeAlarm)]
    [DataRow(null, null, "LED Controller", false, DeviceType.LedController)]
    [DataRow(null, null, null, true, DeviceType.PowerSupply)]
    [DataRow("Glastaster mit Temperatursensor", null, null, false, DeviceType.Switch)]
    [DataRow("Dimmaktor", "Schaltaktor", null, false, DeviceType.Unknown)]
    public async Task ReadOnlySuggestionsMatchOriginalMetadata(string? name, string? catalog, string? application,
        bool powerSupply, DeviceType expected)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var source = file.Project;
        var original = source.Products.Single();
        var product = original with
        {
            Name = name,
            Hardware = original.Hardware! with { IsPowerSupply = powerSupply },
            CatalogItems = [new("inactive", "Heizungsaktor", null, null, "HP1"),
                new("active", catalog, null, null, "HP2")]
        };
        var project = source with
        {
            Products = [product],
            Applications = [source.Applications.Single() with { Name = application }]
        };
        var participant = project.Installations.Single().Devices.Single();
        var direct = new KnxDeviceTypeResolver().Resolve(new(product, participant.HardwareProgramId,
            participant.ApplicationIds, project.Applications.ToDictionary(a => a.Id)));
        Assert.AreEqual(expected, direct.Type);

        var id = await InsertRevision(db, file with { Project = project });
        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("PRAGMA query_only = ON");
        await using var reopened = new ShesDbContext(new DbContextOptionsBuilder<ShesDbContext>()
            .UseSqlite(db.Database.GetDbConnection()).Options);
        var results = await new KnxDeviceTypeSuggestionService(reopened).SuggestAsync(id);
        Assert.AreEqual(direct, results.Single().Recommendation);
        if (expected == DeviceType.Unknown)
            Assert.AreEqual(DeviceTypeStatus.Ambiguous, results.Single().Recommendation.Status);
        Assert.AreEqual(DeviceTypeDataIssue.None, results.Single().Issues);
        Assert.IsEmpty(reopened.ChangeTracker.Entries());
        Assert.IsNull((await reopened.Devices.SingleAsync()).TypeStatus);
    }

    [TestMethod]
    public async Task StoredSuggestionsAreScopedByProjectAndDeviceAndSupportLegacyReferences()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var first = await InsertRevision(db, file);
        var second = await InsertRevision(db, file with { Project = file.Project with { Name = "Other" } });
        db.ChangeTracker.Clear();
        var app = await db.KnxApplications.AsTracking().SingleAsync(a => a.ProjectId == first);
        app.Name = "Jalousieaktor";
        var other = await db.KnxApplications.AsTracking().SingleAsync(a => a.ProjectId == second);
        other.Name = "Dimmaktor";
        var participant = await db.KnxParticipants.AsTracking().SingleAsync(p => p.ProjectId == first);
        participant.ApplicationRefIds.Clear();
        participant.ProductId = null;
        participant.HardwareProgramRefId = null;
        var product = await db.KnxProducts.AsTracking().SingleAsync(p => p.ProjectId == first);
        product.CatalogItemsJson = "invalid";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new KnxDeviceTypeSuggestionService(db);
        var result = (await service.SuggestAsync(first, [participant.DeviceId])).Single();
        Assert.AreEqual(participant.Id, result.ParticipantId);
        Assert.AreEqual(DeviceType.BlindActuator, result.Recommendation.Type);
        Assert.AreEqual(DeviceTypeDataIssue.InvalidCatalog, result.Issues);
        Assert.IsEmpty(await service.SuggestAsync(second, [participant.DeviceId]));
        Assert.AreEqual(DeviceType.DimmingActuator, (await service.SuggestAsync(second)).Single().Recommendation.Type);
    }

    [TestMethod]
    public async Task LegacyVariantRequiresEvidenceAndCanUseStoredHardwareProgram()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var product = file.Project.Products.Single() with
        {
            Name = "Dimmaktor",
            CatalogItems = [new("first", "Dimmaktor", null, null, "HP1")]
        };
        var project = file.Project with
        {
            Products = [product],
            Applications = [file.Project.Applications.Single() with { Name = "Rauchwarnmelder" }]
        };
        var id = await InsertRevision(db, file with { Project = project });
        db.ChangeTracker.Clear();
        var participant = await db.KnxParticipants.AsTracking().SingleAsync();
        participant.ApplicationRefId = null;
        participant.ApplicationRefIds.Clear();
        await db.SaveChangesAsync();
        var service = new KnxDeviceTypeSuggestionService(db);
        Assert.AreEqual(DeviceType.SmokeAlarm, (await service.SuggestAsync(id)).Single().Recommendation.Type);
        participant.HardwareProgramRefId = null;
        await db.SaveChangesAsync();
        var unresolved = (await service.SuggestAsync(id)).Single();
        Assert.AreEqual(DeviceTypeDataIssue.UnresolvedVariant, unresolved.Issues);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, unresolved.Recommendation.Status);
    }

    [TestMethod]
    public async Task MissingReferencesDoNotUseDeviceNameOrAddressAsEvidence()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var id = await InsertRevision(db, ReadRevision());
        db.ChangeTracker.Clear();
        var device = await db.Devices.AsTracking().SingleAsync();
        device.Name = "Dimmaktor";
        var participant = await db.KnxParticipants.AsTracking().SingleAsync();
        participant.ProductId = null;
        participant.ProductRefId = null;
        participant.ApplicationRefIds = ["missing"];
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var result = (await new KnxDeviceTypeSuggestionService(db).SuggestAsync(id)).Single();
        Assert.AreEqual(DeviceTypeStatus.NoMatch, result.Recommendation.Status);
        Assert.AreEqual(DeviceTypeDataIssue.MissingProduct | DeviceTypeDataIssue.MissingApplication, result.Issues);
    }
}
