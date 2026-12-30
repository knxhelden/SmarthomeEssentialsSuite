using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class ProductSuggestionTests
{
    private static readonly Uri Endpoint = new("https://example.invalid/api/v2/product-suggestions.php");
    private static readonly CatalogEntry Entry = new("Demo GmbH", "001", DeviceType.SwitchingActuator);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Server : HttpMessageHandler
    {
        public List<(string Key, string Json)> Requests { get; } = [];
        public HttpStatusCode? Status { get; set; } = HttpStatusCode.Created;
        public bool Wait { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.AreEqual(HttpMethod.Post, request.Method);
            Assert.AreEqual(Endpoint, request.RequestUri);
            Assert.AreEqual("application/json", request.Content!.Headers.ContentType!.MediaType);
            Assert.AreEqual("utf-8", request.Content.Headers.ContentType.CharSet);
            var key = request.Headers.GetValues("Idempotency-Key").Single();
            Assert.MatchesRegex("^[a-f0-9]{32}$", key);
            var json = await request.Content.ReadAsStringAsync(token);
            using var doc = JsonDocument.Parse(json);
            CollectionAssert.AreEquivalent(new[] { "manufacturerName", "orderNumber", "deviceType" },
                doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
            Requests.Add((key, json));
            if (Wait) await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(Status ?? throw new HttpRequestException());
        }
    }

    private static DbContextOptions<ShesDbContext> Options(ShesDbContext db) =>
        new DbContextOptionsBuilder<ShesDbContext>().UseSqlite(db.Database.GetDbConnection()).Options;

    [TestMethod]
    public async Task SharingDefaultsOnAndReEnablingOnlyQueuesActualChanges()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        var options = Options(db);
        var server = new Server();
        using var http = new HttpClient(server);
        var service = new ProductSuggestionService(options, Endpoint, http, TimeProvider.System);
        Assert.IsTrue(service.Enabled);
        service.Enabled = false;
        await db.Database.MigrateAsync();
        Assert.IsFalse(new ProductSuggestionService(options, Endpoint, http, TimeProvider.System).Enabled);
        catalog.Apply([new(null, Entry)]);
        service.Enabled = true;
        catalog.Resolve(Entry, Entry.Type!.Value);
        Assert.IsFalse(await service.SendNextAsync());
        catalog.Resolve(Entry, DeviceType.Switch);
        catalog.Resolve(Entry with { Type = DeviceType.Switch }, DeviceType.DimmingActuator);
        var offline = new ProductSuggestionService(options, null, http, TimeProvider.System);
        Assert.IsTrue(offline.Enabled);
        Assert.IsFalse(await offline.SendNextAsync());
        Assert.IsEmpty(server.Requests);
        Assert.IsTrue(await service.SendNextAsync());
        Assert.IsFalse(await service.SendNextAsync());
        var (key, json) = server.Requests.Single();
        Assert.IsTrue(Guid.TryParseExact(key, "N", out _));
        using var body = JsonDocument.Parse(json);
        var fields = body.RootElement;
        Assert.AreEqual(3, fields.EnumerateObject().Count());
        Assert.AreEqual("Demo GmbH", fields.GetProperty("manufacturerName").GetString());
        Assert.AreEqual("001", fields.GetProperty("orderNumber").GetString());
        Assert.AreEqual("DimmingActuator", fields.GetProperty("deviceType").GetString());
        Assert.ThrowsExactly<ArgumentException>(() => new ProductSuggestionService(options,
            new Uri("http://example.invalid/api/v2/product-suggestions.php"), http, TimeProvider.System));
    }

    [TestMethod]
    public async Task NoSubmissionAfterRollbackConflictDeletionOrWithdrawal()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        var server = new Server();
        using var http = new HttpClient(server);
        var service = new ProductSuggestionService(Options(db), Endpoint, http, TimeProvider.System) { Enabled = true };
        catalog.Apply([new(null, Entry)]);
        catalog.Apply([new(Entry, Entry with { Type = null })]);
        Assert.IsFalse(await service.SendNextAsync());
        catalog.Resolve(Entry with { Type = null }, DeviceType.SwitchingActuator);
        catalog.Delete(Entry);
        Assert.IsFalse(await service.SendNextAsync());
        using (db.Database.BeginTransaction())
            db.Database.ExecuteSqlRaw("INSERT INTO PersonalProductRules VALUES ((SELECT Id FROM Manufacturers LIMIT 1), '1', 1)");
        db.Database.ExecuteSqlRaw("INSERT INTO PersonalProductRules VALUES ((SELECT Id FROM Manufacturers LIMIT 1), '2', 0), ((SELECT Id FROM Manufacturers LIMIT 1), '3', NULL)");
        Assert.IsFalse(await service.SendNextAsync());
        db.Database.ExecuteSqlRaw("INSERT INTO PersonalProductRules VALUES ((SELECT Id FROM Manufacturers LIMIT 1), '4', 1)");
        service.Enabled = false;
        service.Enabled = true;
        Assert.IsFalse(await service.SendNextAsync());
        Assert.IsEmpty(server.Requests);
    }

    [TestMethod]
    public async Task OfflineRetrySurvivesRestartAndReusesKeyUntilDataChanges()
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("shes-suggestions-");
        try
        {
            var options = new DbContextOptionsBuilder<ShesDbContext>().UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = System.IO.Path.Combine(folder.FullName, "test.db"), Pooling = false
            }.ToString()).Options;
            var clock = new Clock();
            var server = new Server { Status = null };
            using var http = new HttpClient(server);
            ProductSuggestionService Restart() => new(options, Endpoint, http, clock);
            using (var first = new ShesDbContext(options))
            {
                await first.Database.MigrateAsync();
                Assert.IsTrue(Restart().Enabled);
                new PersonalCatalog(first).Apply([new(null, Entry)]);
                Assert.IsFalse(await Restart().SendNextAsync());
            }
            var service = Restart();
            Assert.IsTrue(service.Enabled);
            Assert.IsFalse(await service.SendNextAsync());
            clock.Now = clock.Now.AddSeconds(30);
            server.Status = HttpStatusCode.ServiceUnavailable;
            Assert.IsFalse(await service.SendNextAsync());
            clock.Now = clock.Now.AddSeconds(30);
            Assert.IsFalse(await service.SendNextAsync());
            Assert.HasCount(2, server.Requests);
            Assert.AreEqual(server.Requests[0], server.Requests[1]);
            clock.Now = clock.Now.AddSeconds(30);
            server.Status = HttpStatusCode.UnprocessableEntity;
            Assert.IsTrue(await service.SendNextAsync());
            clock.Now = clock.Now.AddDays(1);
            Assert.IsFalse(await service.SendNextAsync());
            using var second = new ShesDbContext(options);
            new PersonalCatalog(second).Resolve(Entry, DeviceType.Switch);
            server.Status = HttpStatusCode.OK;
            Assert.IsTrue(await service.SendNextAsync());
            Assert.AreNotEqual(server.Requests[0].Key, server.Requests.Last().Key);
            service.Enabled = false;
            Assert.IsFalse(Restart().Enabled);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task OnlyVerifiedV2PathIsAllowedAndMissingEndpointNeverFallsBack()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        new PersonalCatalog(db).Apply([new(null, Entry)]);
        var server = new Server { Status = HttpStatusCode.NotFound };
        using var http = new HttpClient(server);
        var options = Options(db);
        Assert.IsFalse(new ProductSuggestionService(options).Available);
        foreach (var url in new[] { "https://example.invalid/api/v1/product-suggestions.php",
            Endpoint + "?project=private", "https://user@example.invalid/api/v2/product-suggestions.php" })
            Assert.ThrowsExactly<ArgumentException>(() => new ProductSuggestionService(options, new Uri(url), http, TimeProvider.System));
        var clock = new Clock();
        var service = new ProductSuggestionService(options, Endpoint, http, clock);
        Assert.IsFalse(await service.SendNextAsync());
        Assert.HasCount(1, server.Requests);
        clock.Now = clock.Now.AddSeconds(30);
        server.Status = HttpStatusCode.OK;
        Assert.IsTrue(await service.SendNextAsync());
        Assert.AreEqual(server.Requests[0], server.Requests[1]);
    }

    [TestMethod]
    public async Task AmbiguousOwnerRemainsPendingAndTechnicalReferencesNeverLeaveTheQueue()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var owner = new Manufacturer { Name = "Example   GmbH", Aliases = ["Example"], KnxRefId = "M-1234" };
        db.Add(owner);
        await db.SaveChangesAsync();
        var catalog = new PersonalCatalog(db);
        catalog.Apply([new(null, Entry with { ManufacturerName = "example", OrderNumber = "001.A /#-2" }),
            new(null, Entry with { OrderNumber = owner.Id.ToString() }),
            new(null, Entry with { OrderNumber = "M-1234_H-1_P-001" }),
            new(null, Entry with { OrderNumber = "P-0001-0_DI-1" }), new(null, Entry)]);
        var other = new Manufacturer { Name = "Other", Aliases = ["example gmbh"] };
        db.Add(other);
        await db.SaveChangesAsync();
        var server = new Server();
        using var http = new HttpClient(server);
        var service = new ProductSuggestionService(Options(db), Endpoint, http, TimeProvider.System);
        Assert.IsTrue(await service.SendNextAsync());
        Assert.IsFalse(await service.SendNextAsync());
        Assert.Contains("Demo GmbH", server.Requests.Single().Json);
        other.Aliases.Clear();
        await db.SaveChangesAsync();
        Assert.IsTrue(await service.SendNextAsync());
        Assert.IsFalse(await service.SendNextAsync());
        Assert.HasCount(2, server.Requests);
        using var payload = JsonDocument.Parse(server.Requests.Last().Json);
        Assert.AreEqual("Example GmbH", payload.RootElement.GetProperty("manufacturerName").GetString());
        Assert.AreEqual("001.A /#-2", payload.RootElement.GetProperty("orderNumber").GetString());
        Assert.DoesNotContain("M-1234", server.Requests.Last().Json);
        Assert.DoesNotContain(owner.Id.ToString(), server.Requests.Last().Json);
    }

    [TestMethod]
    public async Task UpgradeAndRenameRotatePendingKeysAndIgnoreLateAcknowledgements()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync("20261230103524_LocalProductOwners");
        new PersonalCatalog(db).Apply([new(null, Entry)]);
        var queue = new ProductSuggestionQueue(db);
        var original = queue.Next(0)!;
        await db.Database.MigrateAsync();
        Assert.AreNotEqual(original.RequestId, queue.Next(0)!.RequestId);
        var server = new Server { Status = HttpStatusCode.ServiceUnavailable };
        using var http = new HttpClient(server);
        var service = new ProductSuggestionService(Options(db), Endpoint, http, TimeProvider.System);
        Assert.IsFalse(await service.SendNextAsync());
        var previous = server.Requests.Single();
        await db.Manufacturers.Where(m => m.Name == Entry.ManufacturerName)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Name, "Renamed"));
        queue.Complete(previous.Key);
        server.Status = HttpStatusCode.OK;
        Assert.IsTrue(await service.SendNextAsync());
        Assert.AreNotEqual(previous.Key, server.Requests.Last().Key);
        Assert.Contains("Renamed", server.Requests.Last().Json);
        Assert.IsFalse(await service.SendNextAsync());
    }

    [TestMethod]
    public async Task OptOutCancelsActiveRequestAndClearsPendingItems()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var server = new Server { Wait = true };
        using var http = new HttpClient(server);
        var service = new ProductSuggestionService(Options(db), Endpoint, http, TimeProvider.System) { Enabled = true };
        new PersonalCatalog(db).Apply([new(null, Entry), new(null, Entry with { OrderNumber = "002" })]);
        var sending = service.SendNextAsync();
        Assert.HasCount(1, server.Requests);
        service.Enabled = false;
        Assert.IsFalse(await sending.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.IsFalse(new ProductSuggestionQueue(db).Enabled);
        service.Enabled = true;
        Assert.IsFalse(await service.SendNextAsync());
        Assert.HasCount(1, server.Requests);
    }
}
