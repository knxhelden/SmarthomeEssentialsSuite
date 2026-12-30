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
    public string Products => Path.Combine(root.FullName, "v2", "products.json");
    public string Rules => Path.Combine(root.FullName, "v1", "recognition-rules.json");
    public string Manifest => Path.Combine(root.FullName, "manifest.json");

    public TemporaryCatalog()
    {
        root.CreateSubdirectory("v1");
        root.CreateSubdirectory("v2");
        Store = new(root.FullName);
    }

    public void Publish(int version, string products, string rules)
    {
        File.WriteAllText(Products, products);
        File.WriteAllText(Rules, rules);
        object Metadata(string path, string key) => new
        {
            schemaVersion = key == "products" ? 2 : 1,
            count = JsonNode.Parse(File.ReadAllText(path))![key]!.AsArray().Count,
            url = "https://shes.knx-helden.de/catalog/" + (key == "products" ? "v2/" : "v1/") + Path.GetFileName(path),
            sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
        };
        File.WriteAllText(Manifest, JsonSerializer.Serialize(new
        {
            catalogVersion = version,
            publishedAt = DateTimeOffset.UtcNow,
            files = new System.Collections.Generic.Dictionary<string, object>
            {
                ["products.json"] = Metadata(Products, "products"),
                ["recognition-rules.json"] = Metadata(Rules, "rules")
            }
        }));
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
        Assert.AreEqual(2, catalog.Version);
        Assert.AreEqual(20, catalog.Rules.Count(r => r.Specificity == RuleSpecificity.Specific));
        Assert.AreEqual(3, catalog.Rules.Count(r => r.Specificity == RuleSpecificity.General));
        Assert.AreEqual(96, catalog.Rules.Sum(r => r.Keywords.Count));
        Assert.AreEqual(649, catalog.Products.Count);
        Assert.AreEqual(401, catalog.Products.Keys.Count(k => k.ManufacturerName == "MDT technologies GmbH"));
        Assert.AreEqual(248, catalog.Products.Keys.Count(k => k.ManufacturerName == "GIRA Giersiepen"));
        Assert.AreEqual(DeviceType.SwitchingActuator, catalog.Products[new("MDT technologies GmbH", "AKS-0416.03")]);
        Assert.AreEqual(DeviceType.MultifunctionActuator, catalog.Products[new("GIRA Giersiepen", "5023 00")]);
        Assert.IsFalse(catalog.Products.ContainsKey(new("GIRA Giersiepen", "502300")));
    }

    [TestMethod]
    public void InvalidPairsNeverReplaceTheLastValidCatalog()
    {
        using var temp = new TemporaryCatalog();
        var products = OfficialCatalogFormatTests.Read("products");
        var rules = OfficialCatalogFormatTests.Read("recognition-rules");
        File.WriteAllText(temp.Manifest, "{");
        Assert.AreSame(OfficialCatalog.Baseline, temp.Store.Snapshot());
        temp.Publish(3, products, rules);
        var good = temp.Store.Snapshot();
        Assert.AreEqual(3, good.Version);
        temp.Publish(4, products, rules);
        File.Delete(temp.Products);
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(4, products, rules);
        File.AppendAllText(temp.Rules, " ");
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(4, products, rules.Replace("DimmingActuator", "Unknown"));
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(4, products.Replace("Switch", "Unknown"), rules);
        Assert.AreSame(good, temp.Store.Snapshot());
        temp.Publish(4, products, rules);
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
        remote.Publish(3, products, rules);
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
        const string empty = """{"schemaVersion":2,"products":[]}""";
        remote.Publish(4, empty, rules);
        await updates.CheckAsync(true);
        remote.Publish(5, empty, rules.Replace("Dimmaktor", "Testwippe"));
        var progress = new BeforeFirstDevice(() =>
        {
            // The fake HTTP handler returns completed tasks before the first device is evaluated.
            updates.CheckAsync(true).GetAwaiter().GetResult();
            Assert.AreEqual(5, temp.Store.Snapshot().Version);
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
