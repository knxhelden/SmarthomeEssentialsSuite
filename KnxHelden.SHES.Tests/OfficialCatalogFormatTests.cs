using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class OfficialCatalogFormatTests
{
    internal static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Catalog", name + ".json"));

    internal static OfficialCatalog Sample()
    {
        using var temp = new TemporaryCatalog();
        temp.Publish(OfficialCatalog.Baseline.Version + 1, Read("products"), Read("recognition-rules"));
        return temp.Store.Snapshot();
    }

    [TestMethod]
    [DataRow("products", "products")]
    [DataRow("recognition-rules", "rules")]
    public void SchemaListsEverySupportedType(string name, string collection)
    {
        using var schema = JsonDocument.Parse(Read(name + ".schema"));
        var properties = schema.RootElement.GetProperty("properties");
        Assert.AreEqual(name == "products" ? 4 : 1, properties.GetProperty("schemaVersion").GetProperty("const").GetInt32());
        var types = properties.GetProperty(collection).GetProperty("items").GetProperty("properties")
            .GetProperty("deviceType").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray();
        CollectionAssert.AreEquivalent(Enum.GetNames<DeviceType>().Except(["Unknown"]).ToArray(), types);
    }

    [TestMethod]
    public void ProductKeysAreLiteralAndManufacturerSpecific()
    {
        var products = Sample().Products;
        Assert.AreEqual(DeviceType.Switch, products[ProductKey.Create(" demo   gmbh ", " 001 ")!]);
        Assert.AreEqual(DeviceType.BinaryInput, products[new("Demo GmbH", "1")]);
        Assert.AreEqual(DeviceType.SmokeAlarm, products[new("Test AG", "001")]);
        Assert.AreEqual(DeviceType.OtherSensor, products[new("Demo GmbH", "2104 xx")]);
        foreach (var number in new[] { "2104 01", "2104 XX", "2104xx", "2104  xx" })
            Assert.IsFalse(products.ContainsKey(new("Demo GmbH", number)));
        Assert.IsNull(ProductKey.Create(null, "001"));
        Assert.IsNull(ProductKey.Create("Demo GmbH", " "));
    }

    [TestMethod]
    [DataRow("""{"manufacturerId":"131","orderNumber":"1","deviceType":"Switch"}""", "numeric key")]
    [DataRow("""{"manufacturerId":"demo","orderNumber":"1","productName":"Sample","deviceType":"Switch"}""", "old metadata")]
    [DataRow("{}", "missing fields")]
    [DataRow("null", "null entry")]
    [DataRow("""{"manufacturerId":131,"orderNumber":"1","deviceType":"Switch"}""", "invalid manufacturer ID")]
    [DataRow("""{"manufacturerId":"demo","orderNumber":"","deviceType":"Switch"}""", "empty article")]
    [DataRow("""{"manufacturerId":"demo","orderNumber":1,"deviceType":"Switch"}""", "numeric article")]
    [DataRow("""{"manufacturerId":"demo","orderNumber":"1","deviceType":"Switch","hardware":"H"}""", "variant")]
    [DataRow("""{"manufacturerId":"demo","orderNumber":"1","deviceType":"Switch"},{"manufacturerId":"demo","orderNumber":" 1 ","deviceType":"Switch"}""", "normalized duplicate")]
    public void RejectsInvalidProducts(string entries, string reason) =>
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadProducts(
            """{"schemaVersion":4,"products":[""" + entries + "]}"), reason);

    [TestMethod]
    [DataRow("Unknown")]
    [DataRow("Unsupported")]
    [DataRow("switch")]
    [DataRow("8")]
    [DataRow("Switch, BinaryInput")]
    public void BothFilesRequireStableTypeNames(string type)
    {
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadProducts(
            Read("products").Replace("Switch", type)));
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadRules(
            Read("recognition-rules").Replace("DimmingActuator", type)));
    }

    [TestMethod]
    public void RejectsOtherSchemaVersions()
    {
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadProducts("""{"schemaVersion":1,"products":[]}"""));
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadRules("""{"schemaVersion":0,"rules":[]}"""));
    }

    [TestMethod]
    public void NormalizesExamplesUsingResolverWordBoundaries()
    {
        var rules = OfficialCatalogFormat.ReadRules(Read("recognition-rules"));
        Assert.AreEqual(RuleSpecificity.Specific, rules[0].Specificity);
        Assert.Contains("dimm aktor", rules[0].Keywords);
        Assert.Contains("dimming actuator", rules[0].Keywords);
        Assert.AreEqual(RuleSpecificity.General, rules[1].Specificity);
        Assert.Contains("actuator", rules[1].Keywords);
    }

    [TestMethod]
    [DataRow("knx.actuator", "knx.dimming")]
    [DataRow("specific", "high")]
    [DataRow("Dimmaktor", " ")]
    [DataRow("Dimmaktor", "---")]
    [DataRow("Dimmaktor", ".*aktor")]
    [DataRow("Dimmaktor", "")]
    [DataRow("\"keywords\": [", "\"keywords\": [null,")]
    public void RejectsInvalidRules(string before, string after) =>
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadRules(
            Read("recognition-rules").Replace(before, after)));

    [TestMethod]
    public void ContradictoryTermsAreRejectedOnlyAtEqualSpecificity()
    {
        var json = Read("recognition-rules").Replace("\"Aktor\"", "\"DIMM‑AKTOR\"");
        Assert.AreEqual(2, OfficialCatalogFormat.ReadRules(json).Count);
        Assert.Throws<JsonException>(() => OfficialCatalogFormat.ReadRules(json.Replace("general", "specific")));
    }
}

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async Task StoredVersionsShareOfficialKeyAndExistingPersonalDecision()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var original = file.Project.Products.Single();
        var app = file.Project.Applications.Single();
        db.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Demo GmbH" });
        await db.SaveChangesAsync();
        var product = original with { ManufacturerName = "Demo GmbH", OrderNumber = "001" };
        async Task<Guid> Insert(int version) => await InsertRevision(db, file with
        {
            Project = file.Project with
            {
                Name = $"Version {version}",
                Products = [product with { Hardware = original.Hardware! with { Version = version.ToString() } }],
                Applications = [app with { Version = version }]
            }
        });

        await Insert(1);
        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        repo.ChangeDeviceType((await db.Devices.SingleAsync()).Id, DeviceType.BinaryInput);
        var other = await Insert(2);
        var products = OfficialCatalogFormatTests.Sample().Products;
        var rows = await db.KnxProducts.ToListAsync();
        Assert.AreEqual(2, rows.Select(p => p.HardwareVersion).Distinct().Count());
        Assert.AreEqual(2, await db.KnxApplications.Select(a => a.Version).Distinct().CountAsync());
        foreach (var row in rows)
        {
            var participant = await db.KnxParticipants.SingleAsync(p => p.ProjectId == row.ProjectId);
            Assert.AreEqual(DeviceType.Switch, products[ProductKey.From(participant, row)!]);
        }
        var result = (await new KnxDeviceTypeSuggestionService(db).SuggestAsync(other)).Single();
        Assert.AreEqual(DeviceTypeSource.PersonalCatalog, result.Recommendation.Source);
        Assert.AreEqual(DeviceType.BinaryInput, result.Recommendation.Type);
    }
}
