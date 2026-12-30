using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class ProductSuggestionTests
{
    private static readonly Uri Endpoint = new("https://example.invalid/suggestions");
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
            Requests.Add((request.Headers.GetValues("Idempotency-Key").Single(), await request.Content.ReadAsStringAsync(token)));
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
            new Uri("http://example.invalid/"), http, TimeProvider.System));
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
