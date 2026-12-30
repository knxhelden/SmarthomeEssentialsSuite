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
using KnxHelden.SHES.Models.Entities;
using Microsoft.EntityFrameworkCore;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

// A resolver keeps a single snapshot for its entire run.
public sealed class OfficialCatalog
{
    internal const string BaseUrl = "https://shes.knx-helden.de/catalog/v1/";
    internal sealed record FileInfo(int SchemaVersion, int Count, string Url, string Sha256);
    internal sealed record ManufacturerFile(int SchemaVersion, CatalogManufacturer[] Manufacturers);
    internal sealed record Manifest(int SchemaVersion, int CatalogVersion, DateTimeOffset PublishedAt, Dictionary<string, FileInfo> Files);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public IReadOnlyList<CatalogProduct> ProductDetails { get; }
    public IReadOnlyList<CatalogManufacturer> Manufacturers { get; }
    public int Version { get; }
    public IReadOnlyDictionary<ProductKey, DeviceType> Products { get; }
    public IReadOnlyList<CatalogTextRule> Rules { get; }
    internal TextDeviceTypeRule Text { get; }

    private OfficialCatalog(int version, CatalogManufacturer[] manufacturers, IReadOnlyList<CatalogProduct> products,
        IReadOnlyList<CatalogTextRule> rules)
    {
        Version = version;
        Manufacturers = Array.AsReadOnly(manufacturers.Select(m => m with
        {
            Aliases = Array.AsReadOnly(m.Aliases.ToArray())
        }).ToArray());
        ProductDetails = products;
        var byId = Manufacturers.ToDictionary(m => m.Id);
        var index = new Dictionary<ProductKey, DeviceType>();
        foreach (var product in products)
        {
            if (!byId.TryGetValue(product.ManufacturerId, out var manufacturer))
                throw new JsonException($"Unknown manufacturer ID {product.ManufacturerId}.");
            index.Add(new(manufacturer.Name, product.OrderNumber), product.DeviceType);
        }
        Products = index.ToFrozenDictionary();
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
        }, 0) ?? new OfficialCatalog(0, [], [], []));

    internal static OfficialCatalog Baseline => Embedded.Value;
    internal static readonly CatalogStore Local = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SHES", "catalog"));
    public static OfficialCatalog Current => Local.Snapshot();

    public void ImportManufacturers(ShesDbContext db)
    {
        using var transaction = db.Database.BeginTransaction();
        var directory = new ManufacturerDirectory(db.Manufacturers.AsNoTracking());
        foreach (var manufacturer in Manufacturers)
        {
            var names = manufacturer.Aliases.Prepend(manufacturer.Name).ToArray();
            if (names.Any(n => directory.Lookup(n, out _) == ManufacturerMatch.Ambiguous)) continue;
            var owners = names.Select(directory.Find).OfType<Manufacturer>().DistinctBy(m => m.Id).ToArray();
            if (owners.Length > 1) continue;
            var owner = owners.SingleOrDefault() ?? new Manufacturer { Name = manufacturer.Name };
            var existing = owner.Aliases.Prepend(owner.Name).Select(ManufacturerDirectory.Normalize)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var additions = names.Where(existing.Add).ToArray();
            var aliases = JsonSerializer.Serialize(owner.Aliases.Concat(additions));
            if (owners.Length == 0)
                db.Database.ExecuteSql($"INSERT OR IGNORE INTO Manufacturers (Id, Name, Aliases) VALUES ({owner.Id}, {owner.Name}, {aliases})");
            else if (additions.Length > 0)
                db.Database.ExecuteSql($"UPDATE Manufacturers SET Aliases = {aliases} WHERE Id = {owner.Id}");
        }
        transaction.Commit();
    }

    internal static Manifest ParseManifest(byte[] bytes)
    {
        var manifest = JsonSerializer.Deserialize<Manifest>(bytes, Options);
        if (manifest == null || manifest.SchemaVersion != 1 || manifest.CatalogVersion < 1 || manifest.PublishedAt == default)
            throw new JsonException("Invalid catalog manifest.");
        foreach (var name in new[] { "manufacturers.json", "products.json", "recognition-rules.json" })
        {
            if (!manifest.Files.TryGetValue(name, out var file) || file == null || file.SchemaVersion != (name == "products.json" ? 4 : 1) ||
                file.Url != BaseUrl + name || file.Count < 0 ||
                file.Sha256.Length != 64 || !file.Sha256.All(Uri.IsHexDigit))
                throw new JsonException($"Invalid metadata for {name}.");
        }
        return manifest;
    }

    private static CatalogManufacturer[] ReadManufacturers(string json, int count)
    {
        var data = JsonSerializer.Deserialize<ManufacturerFile>(json, Options);
        if (data == null || data.SchemaVersion != 1 || data.Manufacturers.Length != count)
            throw new JsonException("Invalid manufacturer file.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manufacturer in data.Manufacturers)
        {
            if (manufacturer == null || !OfficialCatalogFormat.ValidManufacturerId(manufacturer.Id) || !ids.Add(manufacturer.Id))
                throw new JsonException("Invalid or duplicate manufacturer ID.");
            foreach (var name in manufacturer.Aliases.Prepend(manufacturer.Name))
                if (string.IsNullOrWhiteSpace(name) || name != ManufacturerDirectory.Normalize(name)
                    || Guid.TryParse(name, out _) || !names.Add(name))
                    throw new JsonException("Invalid or duplicate manufacturer name or alias.");
        }

        return data.Manufacturers;
    }

    internal static OfficialCatalog? TryLoad(Func<string, byte[]> read, int currentVersion)
    {
        try
        {
            var manifest = ParseManifest(read("manifest.json"));
            if (manifest.CatalogVersion <= currentVersion) return null;

            string ReadFile(string name, out int count)
            {
                var file = manifest.Files[name];
                var bytes = read(name);
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Checksum mismatch for {name}.");
                count = file.Count;
                return new UTF8Encoding(false, true).GetString(bytes);
            }

            var manufacturers = ReadManufacturers(ReadFile("manufacturers.json", out var manufacturerCount), manufacturerCount);
            var products = OfficialCatalogFormat.ReadProducts(ReadFile("products.json", out var productCount));
            var rules = OfficialCatalogFormat.ReadRules(ReadFile("recognition-rules.json", out var ruleCount));
            if (productCount != products.Count || ruleCount != rules.Count || ruleCount == 0)
                throw new JsonException("Invalid catalog counts.");
            return new OfficialCatalog(manifest.CatalogVersion, manufacturers, products, rules);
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
    private string? activeSlot;
    internal string Root => directory;

    private static OfficialCatalog? Read(string root, int currentVersion)
    {
        var data = Path.Combine(root, "v1");
        return File.Exists(Path.Combine(data, "manifest.json"))
            ? OfficialCatalog.TryLoad(name => File.ReadAllBytes(Path.Combine(data, name)), currentVersion) : null;
    }

    public OfficialCatalog Snapshot()
    {
        lock (gate)
        {
            active ??= OfficialCatalog.Baseline;
            foreach (var slot in new[] { "", "online-a", "online-b" })
            {
                var candidate = Read(Path.Combine(directory, slot), active.Version);
                if (candidate == null) continue;
                active = candidate;
                activeSlot = slot;
            }
            return active;
        }
    }

    // The manifest is the commit point. Never write into the active slot.
    internal bool Install(byte[] manifest, byte[] manufacturers, byte[] products, byte[] rules)
    {
        var candidate = OfficialCatalog.TryLoad(name => name switch
        {
            "manifest.json" => manifest,
            "manufacturers.json" => manufacturers,
            "products.json" => products,
            "recognition-rules.json" => rules,
            _ => throw new InvalidDataException()
        }, 0) ?? throw new InvalidDataException("Invalid catalog release.");

        lock (gate)
        {
            if (candidate.Version <= Snapshot().Version) return false;
            var slot = activeSlot == "online-a" ? "online-b" : "online-a";
            var root = Path.Combine(directory, slot);
            var data = Directory.CreateDirectory(Path.Combine(root, "v1"));
            File.WriteAllBytes(Path.Combine(data.FullName, "manufacturers.json"), manufacturers);
            File.WriteAllBytes(Path.Combine(data.FullName, "products.json"), products);
            File.WriteAllBytes(Path.Combine(data.FullName, "recognition-rules.json"), rules);
            AtomicWrite(Path.Combine(data.FullName, "manifest.json"), manifest);
            activeSlot = slot;
            active = candidate;
            return true;
        }
    }

    internal static void AtomicWrite(string path, byte[] content)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, content);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}

internal sealed class OfficialProductRule(IReadOnlyDictionary<ProductKey, DeviceType> products) : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.OfficialCatalog;

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context) =>
        context.Key is { } key && products.TryGetValue(key, out var type)
            ? type == DeviceType.Unknown ? DeviceTypeMatch.Conflict : new(type, DeviceTypeConfidence.High)
            : null;
}
