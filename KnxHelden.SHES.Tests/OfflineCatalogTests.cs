using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

internal sealed class TemporaryCatalog : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("shes-catalog-");
    public CatalogStore Store { get; }
    public string Products => Path.Combine(root.FullName, "v1", "products.json");
    public string Rules => Path.Combine(root.FullName, "v1", "recognition-rules.json");
    public string Manifest => Path.Combine(root.FullName, "v1", "manifest.json");
    public string Manufacturers => Path.Combine(root.FullName, "v1", "manufacturers.json");

    public TemporaryCatalog()
    {
        root.CreateSubdirectory("v1");
        Store = new(root.FullName);
    }

    public void Publish(int version, string products, string rules, bool useBaselineManufacturers = false)
    {
        File.WriteAllText(Products, products);
        File.WriteAllText(Rules, rules);
        object Metadata(string path, string key) => new
        {
            schemaVersion = key == "products" ? 4 : 1,
            count = JsonNode.Parse(File.ReadAllText(path))![key]!.AsArray().Count,
            url = "https://shes.knx-helden.de/catalog/v1/" + Path.GetFileName(path),
            sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
        };
        File.WriteAllText(Manufacturers, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            manufacturers = (useBaselineManufacturers ? OfficialCatalog.Baseline.Manufacturers : new CatalogManufacturer[]
            {
                new("demo", "Demo GmbH", ["Demo"]), new("test", "Test AG", []), new("standalone", "Standalone AG", [])
            }).Select(m => new { id = m.Id, name = m.Name, aliases = m.Aliases })
        }));
        File.WriteAllText(Manifest, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            catalogVersion = version,
            publishedAt = DateTimeOffset.UtcNow,
            files = new System.Collections.Generic.Dictionary<string, object>
            {
                ["manufacturers.json"] = Metadata(Manufacturers, "manufacturers"),
                ["products.json"] = Metadata(Products, "products"),
                ["recognition-rules.json"] = Metadata(Rules, "rules")
            }
        }));
    }

    public void ReplaceManufacturers(string json)
    {
        File.WriteAllText(Manufacturers, json);
        var manifest = JsonNode.Parse(File.ReadAllText(Manifest))!;
        var file = manifest["files"]!["manufacturers.json"]!;
        file["count"] = JsonNode.Parse(json)!["manufacturers"]!.AsArray().Count;
        file["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Manufacturers)));
        File.WriteAllText(Manifest, manifest.ToJsonString());
    }

    public void Dispose() => root.Delete(true);
}

[TestClass]
public sealed class OfflineCatalogTests
{
    [TestMethod]
    public void EmbeddedReleaseContainsAllOriginalRules()
    {
        using var temp = new TemporaryCatalog();
        var catalog = temp.Store.Snapshot();
        Assert.AreSame(OfficialCatalog.Baseline, catalog);
        Assert.AreEqual(8, catalog.Version);
        Assert.AreEqual(20, catalog.Rules.Count(r => r.Specificity == RuleSpecificity.Specific));
        Assert.AreEqual(3, catalog.Rules.Count(r => r.Specificity == RuleSpecificity.General));
        Assert.AreEqual(96, catalog.Rules.Sum(r => r.Keywords.Count));
        Assert.AreEqual(15, catalog.Manufacturers.Count);
        Assert.AreEqual(3832, catalog.Products.Count);
        Assert.AreEqual(DeviceType.MotionDetector, catalog.Products[new("Schneider Electric Industries SAS", "507Dx350")]);
        Assert.AreEqual(DeviceType.PowerSupply, catalog.Products[new("Berker", "75010009")]);
        Assert.AreEqual(DeviceType.HeatingActuator, catalog.Products[new("Zennio", "ZCL-4HT24")]);
        Assert.AreEqual(DeviceType.PowerSupply, catalog.Products[new("Weinzierl Engineering GmbH", "5207")]);
        Assert.AreEqual(DeviceType.MotionDetector, catalog.Products[new("STEINEL professional", "056339")]);
        Assert.AreEqual(DeviceType.SwitchingActuator, catalog.Products[new("MDT technologies GmbH", "AKS-0416.03")]);
        Assert.AreEqual(DeviceType.MultifunctionActuator, catalog.Products[new("Hager Electro", "TYA604C")]);
        Assert.AreEqual(DeviceType.SwitchingActuator, catalog.Products[new("Siemens", "5WG1 530-1DB31")]);
        Assert.AreEqual(DeviceType.MultifunctionActuator, catalog.Products[new("Elsner Elektronik GmbH", "70550")]);
        Assert.IsFalse(catalog.Products.ContainsKey(new("Theben AG", "9070918"))); // mounting frame
        Assert.AreEqual(15, catalog.ProductDetails.Select(p => p.ManufacturerId).Distinct().Count());
        Assert.AreEqual(DeviceType.SwitchingActuator, catalog.Products[new("MDT technologies GmbH", "AKS-0416.04S")]);
        Assert.AreEqual(DeviceType.MultifunctionActuator, catalog.Products[new("GIRA Giersiepen", "5023 00")]);
        Assert.IsFalse(catalog.Products.ContainsKey(new("GIRA Giersiepen", "502300")));
    }

    [TestMethod]
    [DataRow("Test AG")]
    [DataRow("Demo GmbH", "demo gmbh", "Test AG")]
    public void RejectsMissingOrDuplicateManufacturer(params string[] names)
    {
        using var temp = new TemporaryCatalog();
        temp.Publish(OfficialCatalog.Baseline.Version + 1, OfficialCatalogFormatTests.Read("products"),
            OfficialCatalogFormatTests.Read("recognition-rules"));
        var data = JsonNode.Parse(File.ReadAllText(temp.Manufacturers))!;
        data["manufacturers"] = JsonSerializer.SerializeToNode(names.Select((name, i) => new { id = new[] { "demo", "test", "third" }[i], name, aliases = Array.Empty<string>() }));
        temp.ReplaceManufacturers(data.ToJsonString());
        Assert.AreSame(OfficialCatalog.Baseline, temp.Store.Snapshot());
    }

    [TestMethod]
    public void RenamingManufacturerKeepsProductReferences()
    {
        using var temp = new TemporaryCatalog();
        temp.Publish(OfficialCatalog.Baseline.Version + 1, OfficialCatalogFormatTests.Read("products"),
            OfficialCatalogFormatTests.Read("recognition-rules"));
        temp.ReplaceManufacturers(File.ReadAllText(temp.Manufacturers).Replace("Demo GmbH", "New GmbH"));
        Assert.AreEqual(DeviceType.Switch, temp.Store.Snapshot().Products[new("New GmbH", "001")]);
    }

    [TestMethod]
    public void InvalidFilesNeverReplaceTheLastValidCatalog()
    {
        using var temp = new TemporaryCatalog();
        var products = OfficialCatalogFormatTests.Read("products");
        var rules = OfficialCatalogFormatTests.Read("recognition-rules");
        File.WriteAllText(temp.Manifest, "{");
        Assert.AreSame(OfficialCatalog.Baseline, temp.Store.Snapshot());
        temp.Publish(OfficialCatalog.Baseline.Version + 1, products, rules);
        var good = temp.Store.Snapshot();
        Assert.AreEqual(OfficialCatalog.Baseline.Version + 1, good.Version);
        temp.Publish(OfficialCatalog.Baseline.Version + 2, products, rules);
        File.Delete(temp.Products);
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(OfficialCatalog.Baseline.Version + 2, products, rules);
        File.AppendAllText(temp.Rules, " ");
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(OfficialCatalog.Baseline.Version + 2, products, rules.Replace("DimmingActuator", "Unknown"));
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(OfficialCatalog.Baseline.Version + 2, products.Replace("Switch", "Unknown"), rules);
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(OfficialCatalog.Baseline.Version + 2, products, rules);
        File.WriteAllText(temp.Manifest, File.ReadAllText(temp.Manifest).Replace("\"count\":4", "\"count\":9"));
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(1, products, rules);
        Assert.AreSame(good, temp.Store.Snapshot());
    }
}

public sealed partial class EtsProjectReaderTests
{
    private sealed class BeforeFirstDevice(Action publish) : IProgress<DeviceDetectionProgress>
    {
        public void Report(DeviceDetectionProgress value)
        {
            if (value.Completed == 0) publish();
        }
    }

    [TestMethod]
    public async Task ArticleAndRuleChangesOnlyAffectNewSuggestions()
    {
        using var temp = new TemporaryCatalog();
        using var remote = new TemporaryCatalog();
        using var http = new HttpClient(new CatalogServer(remote));
        var updates = new CatalogUpdateService(temp.Store, http, TimeProvider.System);
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        db.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Demo", Aliases = ["Demo GmbH"] });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var file = ReadRevision();
        var product = file.Project.Products.Single() with
        {
            ManufacturerName = "Demo GmbH", OrderNumber = "001", Name = "Testwippe",
            CatalogItems = [], Hardware = null
        };
        var id = await InsertRevision(db, file with { Project = file.Project with { Products = [product] } });
        var service = new KnxDeviceTypeSuggestionService(db) { Catalog = temp.Store };
        async Task<DeviceTypeResolution> Suggest() => (await service.SuggestAsync(id)).Single().Recommendation;
        var products = OfficialCatalogFormatTests.Read("products");
        var rules = OfficialCatalogFormatTests.Read("recognition-rules");
        remote.Publish(OfficialCatalog.Baseline.Version + 1, products, rules);
        await updates.CheckAsync(true);
        var original = await Suggest();
        Assert.AreEqual(DeviceTypeSource.OfficialCatalog, original.Source);
        Assert.AreEqual(DeviceType.Switch, original.Type);

        var personal = new PersonalCatalog(db);
        var entry = new CatalogEntry("Demo", "001", DeviceType.BinaryInput);
        personal.Apply([new(null, entry)]);
        Assert.AreEqual(DeviceTypeSource.PersonalCatalog, (await Suggest()).Source);
        personal.Apply([new(entry, entry with { Type = null })]);
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, (await Suggest()).Status);
        personal.Delete(personal.Read().Single());
        const string empty = """{"schemaVersion":4,"products":[]}""";
        remote.Publish(OfficialCatalog.Baseline.Version + 2, empty, rules);
        await updates.CheckAsync(true);
        remote.Publish(OfficialCatalog.Baseline.Version + 3, empty, rules.Replace("Dimmaktor", "Testwippe"));
        var progress = new BeforeFirstDevice(() =>
        {
            // The fake HTTP handler returns completed tasks before the first device is evaluated.
            updates.CheckAsync(true).GetAwaiter().GetResult();
            Assert.AreEqual(OfficialCatalog.Baseline.Version + 3, temp.Store.Snapshot().Version);
        });
        var pending = (await service.SuggestAsync(id, progress: progress)).Single().Recommendation;
        Assert.AreEqual(DeviceTypeStatus.NoMatch, pending.Status);
        var updated = await Suggest();
        Assert.AreEqual(DeviceTypeSource.Text, updated.Source);
        Assert.AreEqual(DeviceType.DimmingActuator, updated.Type);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, pending.Status);
        Assert.AreEqual(DeviceType.Switch, original.Type);
        Assert.AreEqual(DeviceType.Unknown, (await db.Devices.SingleAsync()).Type);
    }
}
