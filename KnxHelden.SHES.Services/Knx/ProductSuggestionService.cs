#nullable enable
using System;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Enumerations;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Services.Knx;

public sealed class ProductSuggestionService
{
    // Set the production HTTPS endpoint only once #63 is deployed and verified.
    private static readonly Uri? ProductionEndpoint = null;
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 65536 };

    private readonly DbContextOptions<ShesDbContext> options;
    private readonly Uri? endpoint;
    private readonly HttpClient http;
    private readonly TimeProvider clock;
    private readonly object gate = new();
    private CancellationTokenSource? active;

    public ProductSuggestionService(DbContextOptions<ShesDbContext> options)
        : this(options, ProductionEndpoint, Client, TimeProvider.System) { }

    internal ProductSuggestionService(DbContextOptions<ShesDbContext> options, Uri? endpoint,
        HttpClient http, TimeProvider clock)
    {
        if (endpoint != null && (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("HTTPS required.", nameof(endpoint));
        this.options = options;
        this.endpoint = endpoint;
        this.http = http;
        this.clock = clock;
    }

    public bool Available => endpoint != null;

    public bool Enabled
    {
        get
        {
            using var db = new ShesDbContext(options);
            return new ProductSuggestionQueue(db).Enabled;
        }
        set
        {
            lock (gate)
            {
                using var db = new ShesDbContext(options);
                new ProductSuggestionQueue(db).SetEnabled(value);
                if (!value) active?.Cancel();
            }
        }
    }

    public async Task RunAsync(CancellationToken token)
    {
        if (!Available) return;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (await SendNextAsync(token)) continue;
                }
                catch (DbException ex) { Trace.TraceWarning("Suggestion database error: {0}", ex.ErrorCode); }
                await Task.Delay(TimeSpan.FromSeconds(30), clock, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal async Task<bool> SendNextAsync(CancellationToken token = default)
    {
        if (endpoint == null || token.IsCancellationRequested) return false;
        using var db = new ShesDbContext(options);
        var queue = new ProductSuggestionQueue(db);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        ProductSuggestionQueue.Pending item;
        Task<HttpStatusCode> send;
        lock (gate)
        {
            if (active != null || queue.Next(clock.GetUtcNow().ToUnixTimeSeconds()) is not { } next) return false;
            item = next;
            var key = ProductKey.Create(item.ManufacturerName, item.OrderNumber);
            var type = (DeviceType)item.Type;
            if (key == null || type == DeviceType.Unknown || !Enum.IsDefined(type))
            {
                queue.Complete(item.RequestId);
                return true;
            }
            active = cancellation;
            send = PostAsync(key, type, item.RequestId, cancellation.Token);
        }

        try
        {
            try
            {
                var status = await send.ConfigureAwait(false);
                if ((int)status is >= 200 and < 300 or 400 or 409 or 413 or 422)
                {
                    queue.Complete(item.RequestId);
                    return true;
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return false; }
            catch (OperationCanceledException) { /* HTTP timeout */ }
            catch (HttpRequestException) { /* Offline or TLS failure */ }

            var seconds = Math.Min(3600, 30 << Math.Min(item.Attempts, 7));
            queue.Retry(item.RequestId, clock.GetUtcNow().ToUnixTimeSeconds() + seconds);
            return false;
        }
        finally
        {
            lock (gate) active = null;
        }
    }

    private async Task<HttpStatusCode> PostAsync(ProductKey key, DeviceType type, string requestId, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(new
        {
            manufacturerName = key.ManufacturerName,
            orderNumber = key.OrderNumber,
            deviceType = type.ToString()
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Idempotency-Key", requestId);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        return response.StatusCode;
    }
}
