#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Services.Knx;

public enum CatalogUpdateResult { Never, Current, Updated, Interrupted, NetworkError, CertificateError, InvalidCatalog, StorageError }

public sealed record CatalogUpdateState([property: JsonRequired] bool Automatic = true, DateTimeOffset? LastCheck = null,
    CatalogUpdateResult Result = CatalogUpdateResult.Never);

public sealed class CatalogUpdateService
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 32 * 1024 * 1024
    };
    private readonly CatalogStore store;
    private readonly HttpClient http;
    private readonly TimeProvider clock;
    private readonly string path;
    private readonly object gate = new();
    public CatalogUpdateState State { get; private set; }
    public bool IsChecking { get; private set; }
    public event Action? Changed;
    public event Action? Installed;

    public CatalogUpdateService() : this(OfficialCatalog.Local, Client, TimeProvider.System) { }

    internal CatalogUpdateService(CatalogStore store, HttpClient http, TimeProvider clock)
    {
        this.store = store;
        this.http = http;
        this.clock = clock;
        path = Path.Combine(store.Root, "update-state.json");
        State = ReadState();
    }

    private CatalogUpdateState ReadState()
    {
        try
        {
            if (!File.Exists(path)) return new();
            var state = JsonSerializer.Deserialize<CatalogUpdateState>(File.ReadAllBytes(path));
            if (state != null && Enum.IsDefined(state.Result)) return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged settings file must not silently enable network access.
        }
        return new(false, null, CatalogUpdateResult.StorageError);
    }

    private bool Save(CatalogUpdateState state)
    {
        try
        {
            Directory.CreateDirectory(store.Root);
            CatalogStore.AtomicWrite(path, JsonSerializer.SerializeToUtf8Bytes(state));
            State = state;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            State = State with { Result = CatalogUpdateResult.StorageError };
            return false;
        }
    }

    public void SetAutomatic(bool enabled)
    {
        lock (gate) Save(State with { Automatic = enabled });
        Changed?.Invoke();
    }

    public async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        try
        {
            do { await CheckAsync(false, token); }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public async Task CheckAsync(bool manual, CancellationToken token = default)
    {
        bool started;
        lock (gate)
        {
            if (IsChecking || token.IsCancellationRequested) return;
            var now = clock.GetUtcNow();
            if (!manual && (!State.Automatic || now - State.LastCheck < TimeSpan.FromDays(1))) return;
            // Record the attempt before contacting the server, including failed or interrupted checks.
            started = IsChecking = Save(State with { LastCheck = now, Result = CatalogUpdateResult.Interrupted });
        }
        Changed?.Invoke();
        if (!started) return;

        CatalogUpdateResult result = CatalogUpdateResult.Interrupted;
        try
        {
            var bytes = await Download("manifest.json", token).ConfigureAwait(false);
            var manifest = OfficialCatalog.ParseManifest(bytes);
            result = CatalogUpdateResult.Current;
            if (manifest.CatalogVersion > store.Snapshot().Version)
            {
                var manufacturers = await Download("manufacturers.json", token).ConfigureAwait(false);
                var products = await Download("products.json", token).ConfigureAwait(false);
                var rules = await Download("recognition-rules.json", token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (store.Install(bytes, manufacturers, products, rules))
                {
                    Installed?.Invoke();
                    result = CatalogUpdateResult.Updated;
                }
            }
        }
        catch (HttpRequestException ex)
        {
            result = ex.HttpRequestError == HttpRequestError.SecureConnectionError
                ? CatalogUpdateResult.CertificateError : CatalogUpdateResult.NetworkError;
        }
        catch (OperationCanceledException)
        {
            result = token.IsCancellationRequested ? CatalogUpdateResult.Interrupted : CatalogUpdateResult.NetworkError;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException) { result = CatalogUpdateResult.InvalidCatalog; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Data.Common.DbException) { result = CatalogUpdateResult.StorageError; }
        finally
        {
            lock (gate)
            {
                Save(State with { Result = result });
                IsChecking = false;
            }
            Changed?.Invoke();
        }
    }

    private async Task<byte[]> Download(string name, CancellationToken token)
    {
        using var response = await http.GetAsync(OfficialCatalog.BaseUrl + name, token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }
}
