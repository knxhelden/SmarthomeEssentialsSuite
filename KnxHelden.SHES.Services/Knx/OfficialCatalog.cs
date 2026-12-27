#nullable enable
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

// A resolver keeps a single snapshot for its entire run.
public sealed class OfficialCatalog
{
    private sealed record FileInfo(int SchemaVersion, int Count, string Url, string Sha256);
    private sealed record Manifest(int CatalogVersion, DateTimeOffset PublishedAt, Dictionary<string, FileInfo> Files);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public int Version { get; }
    public IReadOnlyDictionary<ProductKey, DeviceType> Products { get; }
    public IReadOnlyList<CatalogTextRule> Rules { get; }
    internal TextDeviceTypeRule Text { get; }

    private OfficialCatalog(int version, IReadOnlyDictionary<ProductKey, DeviceType> products,
        IReadOnlyList<CatalogTextRule> rules)
    {
        Version = version;
        Products = products.ToFrozenDictionary();
        Rules = Array.AsReadOnly(rules.Select(r => r with { Keywords = Array.AsReadOnly(r.Keywords.ToArray()) }).ToArray());
        Text = new(Rules);
    }

    private static readonly Lazy<OfficialCatalog> Embedded = new(() =>
        TryLoad(name =>
        {
            using var stream = typeof(OfficialCatalog).Assembly.GetManifestResourceStream("SHES.Catalog." + name)
                ?? throw new FileNotFoundException(name);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }, 0) ?? new OfficialCatalog(0, new Dictionary<ProductKey, DeviceType>(), []));

    internal static OfficialCatalog Baseline => Embedded.Value;
    internal static readonly CatalogStore Local = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHES", "catalog"));
    public static OfficialCatalog Current => Local.Snapshot();

    internal static OfficialCatalog? TryLoad(Func<string, byte[]> read, int currentVersion)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(read("manifest.json"), Options);
            if (manifest == null || manifest.CatalogVersion <= currentVersion) return null;
            if (manifest.Files.Count != 2 || manifest.PublishedAt == default)
                throw new JsonException("Invalid catalog manifest.");

            string ReadFile(string name, out int count)
            {
                if (!manifest.Files.TryGetValue(name, out var file) || file == null || file.SchemaVersion != 1 ||
                    file.Url != "https://shes.knx-helden.de/catalog/v1/" + name)
                    throw new JsonException($"Invalid metadata for {name}.");
                var bytes = read(name);
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Checksum mismatch for {name}.");
                count = file.Count;
                return new UTF8Encoding(false, true).GetString(bytes);
            }

            var products = OfficialCatalogFormat.ReadProducts(ReadFile("products.json", out var productCount));
            var rules = OfficialCatalogFormat.ReadRules(ReadFile("recognition-rules.json", out var ruleCount));
            if (productCount != products.Count || ruleCount != rules.Count || ruleCount == 0)
                throw new JsonException("Invalid catalog counts.");
            return new OfficialCatalog(manifest.CatalogVersion, products, rules);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or DecoderFallbackException or InvalidDataException)
        {
            Trace.TraceWarning("SHES catalog: {0}", ex.Message);
            return null;
        }
    }
}

internal sealed class CatalogStore(string directory)
{
    private readonly object gate = new();
    private OfficialCatalog? active;

    public OfficialCatalog Snapshot()
    {
        lock (gate)
        {
            active ??= OfficialCatalog.Baseline;
            var manifest = Path.Combine(directory, "manifest.json");
            if (File.Exists(manifest))
                active = OfficialCatalog.TryLoad(name => File.ReadAllBytes(name == "manifest.json" ? manifest :
                    Path.Combine(directory, "v1", name)), active.Version) ?? active;
            return active;
        }
    }
}

internal sealed class OfficialProductRule(OfficialCatalog catalog) : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.OfficialCatalog;

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context) =>
        context.Key is { } key && catalog.Products.TryGetValue(key, out var type)
            ? new(type, DeviceTypeConfidence.High) : null;
}
