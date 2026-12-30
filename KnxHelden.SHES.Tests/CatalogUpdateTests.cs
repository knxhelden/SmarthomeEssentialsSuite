using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Services.Knx;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

internal sealed class CatalogServer(TemporaryCatalog source) : HttpMessageHandler
{
    public int Requests { get; private set; }
    public string? Fault { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Requests++;
        if (Fault == "tls") throw new HttpRequestException(HttpRequestError.SecureConnectionError);
        var path = request.RequestUri!.AbsoluteUri switch
        {
            OfficialCatalog.BaseUrl + "manifest.json" => source.Manifest,
            OfficialCatalog.BaseUrl + "manufacturers.json" => source.Manufacturers,
            OfficialCatalog.BaseUrl + "products.json" => source.Products,
            OfficialCatalog.BaseUrl + "recognition-rules.json" => source.Rules,
            _ => throw new AssertFailedException(request.RequestUri.ToString())
        };
        if (path == source.Rules && Fault == "disconnect") throw new HttpRequestException();
        if (path == source.Rules && Fault == "pause") return WaitForCancellation(token);
        if (!File.Exists(path)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(File.ReadAllBytes(path))
        });
    }

    private static async Task<HttpResponseMessage> WaitForCancellation(CancellationToken token)
    {
        await Task.Delay(Timeout.Infinite, token);
        throw new AssertFailedException();
    }
}

[TestClass]
public sealed class CatalogUpdateTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static void Publish(TemporaryCatalog source, int version) =>
        source.Publish(version, OfficialCatalogFormatTests.Read("products"), OfficialCatalogFormatTests.Read("recognition-rules"));

    [TestMethod]
    public async Task CancellationPreservesVersionAndBlocksConcurrentRequests()
    {
        using var remote = new TemporaryCatalog();
        using var local = new TemporaryCatalog();
        using var cancellation = new CancellationTokenSource();
        var server = new CatalogServer(remote) { Fault = "pause" };
        using var http = new HttpClient(server);
        var service = new CatalogUpdateService(local.Store, http, TimeProvider.System);
        Publish(remote, OfficialCatalog.Baseline.Version + 1);
        var check = service.CheckAsync(false, cancellation.Token);
        Assert.IsTrue(service.IsChecking);
        await service.CheckAsync(true);
        Assert.AreEqual(4, server.Requests);
        service.SetAutomatic(false);
        cancellation.Cancel();
        await check;
        Assert.IsFalse(service.IsChecking);
        var restart = new CatalogUpdateService(new CatalogStore(local.Store.Root), http, TimeProvider.System);
        Assert.IsFalse(restart.State.Automatic);
        Assert.AreEqual(CatalogUpdateResult.Interrupted, restart.State.Result);
        Assert.AreSame(OfficialCatalog.Baseline, new CatalogStore(local.Store.Root).Snapshot());
        server.Fault = null;
        await restart.CheckAsync(true);
        Assert.AreEqual(CatalogUpdateResult.Updated, restart.State.Result);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("{}")]
    [DataRow("{\"Automatic\":false,\"Result\":999}")]
    public async Task InvalidSettingsDoNotEnableAutomaticChecks(string json)
    {
        using var local = new TemporaryCatalog();
        File.WriteAllText(Path.Combine(local.Store.Root, "update-state.json"), json);
        var server = new CatalogServer(local);
        using var http = new HttpClient(server);
        var service = new CatalogUpdateService(local.Store, http, TimeProvider.System);
        await service.CheckAsync(false);
        Assert.AreEqual(0, server.Requests);
        Assert.AreEqual(CatalogUpdateResult.StorageError, service.State.Result);
    }

    [TestMethod]
    public async Task DisabledAndDailyChecksPersistAcrossRestartsAndManualChecksBypassBoth()
    {
        using var remote = new TemporaryCatalog();
        using var local = new TemporaryCatalog();
        var server = new CatalogServer(remote);
        using var http = new HttpClient(server);
        var clock = new Clock();
        CatalogUpdateService Restart() => new(new CatalogStore(local.Store.Root), http, clock);
        Restart().SetAutomatic(false);
        await Restart().CheckAsync(false);
        Assert.AreEqual(0, server.Requests);
        Publish(remote, OfficialCatalog.Baseline.Version + 1);
        await Restart().CheckAsync(true);
        Assert.AreEqual(4, server.Requests);
        Assert.AreEqual(CatalogUpdateResult.Updated, Restart().State.Result);
        Assert.IsFalse(Restart().State.Automatic);
        await Restart().CheckAsync(true);
        Assert.AreEqual(5, server.Requests);
        Assert.AreEqual(CatalogUpdateResult.Current, Restart().State.Result);
        Restart().SetAutomatic(true);
        clock.Now = clock.Now.AddHours(23);
        await Restart().CheckAsync(false);
        Assert.AreEqual(5, server.Requests);
        clock.Now = clock.Now.AddHours(1);
        server.Fault = "tls";
        await Restart().CheckAsync(false);
        await Restart().CheckAsync(false);
        Assert.AreEqual(6, server.Requests);
        Assert.AreEqual(clock.Now, Restart().State.LastCheck);
        Assert.AreEqual(CatalogUpdateResult.CertificateError, Restart().State.Result);
        server.Fault = null;
        Publish(remote, 1);
        await Restart().CheckAsync(true);
        Assert.AreEqual(7, server.Requests);
        Assert.AreEqual(OfficialCatalog.Baseline.Version + 1, local.Store.Snapshot().Version);
    }

    [TestMethod]
    [DataRow("disconnect", CatalogUpdateResult.NetworkError)]
    [DataRow("missing", CatalogUpdateResult.NetworkError)]
    [DataRow("tls", CatalogUpdateResult.CertificateError)]
    [DataRow("manufacturerChecksum", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("checksum", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("count", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("url", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("schemaVersion", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("rules", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("manifest", CatalogUpdateResult.InvalidCatalog)]
    [DataRow("disk", CatalogUpdateResult.StorageError)]
    public async Task FailedUpdatePreservesInstalledPair(string fault, CatalogUpdateResult expected)
    {
        using var remote = new TemporaryCatalog();
        using var local = new TemporaryCatalog();
        var server = new CatalogServer(remote);
        using var http = new HttpClient(server);
        var service = new CatalogUpdateService(local.Store, http, TimeProvider.System);
        Publish(remote, OfficialCatalog.Baseline.Version + 1);
        await service.CheckAsync(true);
        var before = local.Store.Snapshot();
        Assert.AreEqual(OfficialCatalog.Baseline.Version + 1, before.Version);
        Publish(remote, OfficialCatalog.Baseline.Version + 2);
        server.Fault = fault;
        switch (fault)
        {
            case "manifest": File.WriteAllText(remote.Manifest, "{"); break;
            case "missing": File.Delete(remote.Rules); break;
            case "manufacturerChecksum": File.AppendAllText(remote.Manufacturers, " "); break;
            case "checksum": File.AppendAllText(remote.Products, " "); break;
            case "rules": remote.Publish(OfficialCatalog.Baseline.Version + 2, File.ReadAllText(remote.Products),
                File.ReadAllText(remote.Rules).Replace("DimmingActuator", "Unknown")); break;
            case "disk": Directory.CreateDirectory(Path.Combine(local.Store.Root, "online-b", "v1", "recognition-rules.json")); break;
            case "url" or "count" or "schemaVersion":
                var manifest = JsonNode.Parse(File.ReadAllText(remote.Manifest))!;
                manifest["files"]!["recognition-rules.json"]![fault] = fault == "url"
                    ? JsonValue.Create("https://example.org/rules.json") : JsonValue.Create(100);
                File.WriteAllText(remote.Manifest, manifest.ToJsonString());
                break;
        }
        await service.CheckAsync(true);
        if (fault == "url") Assert.AreEqual(5, server.Requests);
        Assert.AreEqual(expected, service.State.Result);
        Assert.AreSame(before, local.Store.Snapshot());
        Assert.AreEqual(OfficialCatalog.Baseline.Version + 1, new CatalogStore(local.Store.Root).Snapshot().Version);
    }

    [TestMethod]
    public async Task DamagedDownloadsFallBackToPreviousReleaseThenEmbeddedBase()
    {
        using var remote = new TemporaryCatalog();
        using var local = new TemporaryCatalog();
        using var http = new HttpClient(new CatalogServer(remote));
        var service = new CatalogUpdateService(local.Store, http, TimeProvider.System);
        foreach (var version in new[] { OfficialCatalog.Baseline.Version + 1, OfficialCatalog.Baseline.Version + 2, OfficialCatalog.Baseline.Version + 3 })
        {
            Publish(remote, version);
            await service.CheckAsync(true);
            Assert.AreEqual(version, new CatalogStore(local.Store.Root).Snapshot().Version);
        }
        File.Delete(Path.Combine(local.Store.Root, "online-a", "v1", "products.json"));
        Assert.AreEqual(OfficialCatalog.Baseline.Version + 2, new CatalogStore(local.Store.Root).Snapshot().Version);
        File.Delete(Path.Combine(local.Store.Root, "online-b", "v1", "manufacturers.json"));
        Assert.AreSame(OfficialCatalog.Baseline, new CatalogStore(local.Store.Root).Snapshot());
    }
}
