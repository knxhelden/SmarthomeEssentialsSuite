using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private sealed record Sample(string Id, DeviceType Expected, string? Name, params EtsComObject[] Ports);
    private sealed record Observation(Sample Sample, DeviceTypeResolution Proposal)
    {
        public bool Unknown => Proposal.Status != DeviceTypeStatus.Matched || Proposal.Type == DeviceType.Unknown;
        public bool Wrong => !Unknown && Proposal.Type != Sample.Expected;
        public bool Correct => !Unknown && !Wrong;
    }

    private static void ReportQuality(string version, Observation[] rows)
    {
        Console.WriteLine($"Synthetische Daten vor Übernahme | {version}");
        static void Print(string label, IEnumerable<Observation> group)
        {
            var items = group.ToArray();
            Console.WriteLine($"{label}: richtig {items.Count(x => x.Correct)}, falsch {items.Count(x => x.Wrong)}, " +
                $"unbekannt {items.Count(x => x.Unknown)} (davon mehrdeutig {items.Count(x => x.Proposal.Status == DeviceTypeStatus.Ambiguous)})");
        }
        Print("Gesamt", rows);
        foreach (var group in rows.GroupBy(x => (x.Sample.Expected, x.Proposal.Source)))
            Print($"{group.Key.Expected} / {group.Key.Source}", group);
        foreach (var row in rows.Where(x => !x.Correct))
            Console.WriteLine($"{row.Sample.Id}: Soll {row.Sample.Expected}, Ist {row.Proposal.Type} ({row.Proposal.Status}, {row.Proposal.Source})");
    }

    private static byte[] EmbeddedBytes(string name)
    {
        using var stream = typeof(OfficialCatalog).Assembly.GetManifestResourceStream("SHES.Catalog." + name)!;
        using var data = new MemoryStream();
        stream.CopyTo(data);
        return data.ToArray();
    }

    [TestMethod]
    public async Task CompareDetectionQuality()
    {
        // Expected types describe the device, independently of any catalog keywords.
        Sample[] cases =
        [
            new("glass", DeviceType.Switch, "Glastaster mit Temperatursensor"),
            new("rgb", DeviceType.LedController, "RGBW LED-Controller"),
            new("indicator", DeviceType.Unknown, "LED-Anzeige"),
            new("smoke", DeviceType.SmokeAlarm, "Rauchwarnmelder"),
            new("mixed", DeviceType.Unknown, "Schaltaktor / Dimmaktor"),
            new("incomplete", DeviceType.DimmingActuator, null, Port(1, "Dimmen")),
            new("button", DeviceType.Switch, null, Port(1, "Schalten", true), Port(2, "Dimmen", true)),
            new("dimmer", DeviceType.DimmingActuator, null, Port(1, "Schalten"), Port(2, "Dimmen")),
            new("blind", DeviceType.BlindActuator, null, Port(1, "Auf/Ab"), Port(2, "Stopp")),
            new("heating", DeviceType.HeatingActuator, null, Port(1, "Stellgröße"), Port(2, "Ventilstatus", true))
        ];

        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projects = new Dictionary<string, Guid>();
        foreach (var sample in cases)
        {
            var file = DetectionFixture(sample.Name, sample.Ports);
            var product = file.Project.Products.Single() with { OrderNumber = sample.Id };
            projects.Add(sample.Id, await InsertRevision(db, file with
            {
                Project = file.Project with { Name = sample.Id, Products = [product] }
            }));
            db.ChangeTracker.Clear();
        }
        await db.Database.ExecuteSqlRawAsync("PRAGMA query_only = ON");
        using var catalog = new TemporaryCatalog();
        var service = new KnxDeviceTypeSuggestionService(db) { Catalog = catalog.Store };

        async Task<Observation[]> Measure(byte[] rules)
        {
            var results = new List<Observation>();
            foreach (var sample in cases)
            {
                var proposal = (await service.SuggestAsync(projects[sample.Id])).Single().Recommendation;
                results.Add(new(sample, proposal));
            }
            var version = catalog.Store.Snapshot().Version;
            ReportQuality($"Katalog {version} | Regeln SHA-256 {Convert.ToHexString(SHA256.HashData(rules))}", results.ToArray());
            return results.ToArray();
        }

        var original = EmbeddedBytes("recognition-rules.json");
        var before = await Measure(original);
        var directory = Environment.GetEnvironmentVariable("SHES_QUALITY_CATALOG");
        if (string.IsNullOrWhiteSpace(directory))
        {
            // Deliberately break two keywords in an isolated test release to prove the comparison works.
            var changed = Encoding.UTF8.GetString(original)
                .Replace("\"led controller\"", "\"led\"")
                .Replace("\"rauchwarnmelder\"", "\"testmelder\"");
            catalog.Publish(OfficialCatalog.Baseline.Version + 1, Encoding.UTF8.GetString(EmbeddedBytes("products.json")), changed, useBaselineManufacturers: true);
        }
        else
        {
            File.Copy(Path.Combine(directory, "v1", "manifest.json"), catalog.Manifest);
            File.Copy(Path.Combine(directory, "v1", "manufacturers.json"), catalog.Manufacturers);
            File.Copy(Path.Combine(directory, "v1", "products.json"), catalog.Products);
            File.Copy(Path.Combine(directory, "v1", "recognition-rules.json"), catalog.Rules);
        }
        Assert.IsTrue(catalog.Store.Snapshot().Version > OfficialCatalog.Baseline.Version,
            "Der Vergleich benötigt einen gültigen Katalog mit höherer Version.");
        var after = await Measure(File.ReadAllBytes(catalog.Rules));
        var changes = before.Zip(after).ToArray();
        var errors = changes.Where(x => x.Second.Wrong && x.First.Proposal.Type != x.Second.Proposal.Type)
            .Select(x => x.First.Sample.Id).ToArray();
        var lost = changes.Where(x => x.First.Correct && !x.Second.Correct).Select(x => x.First.Sample.Id).ToArray();
        Console.WriteLine($"Neue Fehlzuordnungen: [{string.Join(", ", errors)}] | Verlorene Treffer: [{string.Join(", ", lost)}]");
        Assert.IsFalse(await db.Devices.AnyAsync(d => d.TypeStatus != null));
        Assert.IsFalse(before.Any(x => x.Wrong));
        Assert.AreEqual(7, before.Count(x => x.Correct));
        Assert.AreEqual(1, before.Count(x => x.Proposal.Status == DeviceTypeStatus.Ambiguous));
        if (string.IsNullOrWhiteSpace(directory))
        {
            CollectionAssert.AreEqual(new[] { "indicator" }, errors);
            CollectionAssert.AreEqual(new[] { "smoke" }, lost);
        }
        else
        {
            Assert.IsEmpty(errors);
            Assert.IsEmpty(lost);
        }
    }
}
