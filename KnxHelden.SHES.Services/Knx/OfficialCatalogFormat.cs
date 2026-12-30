#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

public enum RuleSpecificity { Specific, General }

public sealed record CatalogTextRule(string Id, DeviceType DeviceType, RuleSpecificity Specificity,
    IReadOnlyList<string> Keywords);

public sealed record CatalogManufacturer(string Id, string Name, IReadOnlyList<string> Aliases);
public sealed record CatalogProduct(string ManufacturerId, string OrderNumber, DeviceType DeviceType);

public static class OfficialCatalogFormat
{
    private sealed record ProductFile(int SchemaVersion, Product[] Products);
    private sealed record Product(string ManufacturerId, string OrderNumber, string DeviceType);
    private sealed record RuleFile(int SchemaVersion, Rule[] Rules);
    private sealed record Rule(string Id, string DeviceType, string Specificity, string[] Keywords);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static DeviceType ParseType(string value, string location)
    {
        if (!Enum.IsDefined(typeof(DeviceType), value) || value == nameof(DeviceType.Unknown))
            throw new JsonException($"{location}: invalid deviceType '{value}'.");
        return Enum.Parse<DeviceType>(value);
    }

    internal static bool ValidManufacturerId(string id) =>
        Regex.IsMatch(id, @"\A[a-z][a-z0-9]*(-[a-z0-9]+)*\z", RegexOptions.NonBacktracking);

    public static IReadOnlyList<CatalogProduct> ReadProducts(string json)
    {
        if (JsonSerializer.Deserialize<ProductFile>(json, Options) is not { SchemaVersion: 4 } file)
            throw new JsonException("products.json: expected schemaVersion 4.");

        var products = new List<CatalogProduct>();
        var keys = new HashSet<(string, string)>();
        foreach (var item in file.Products)
        {
            if (item == null || !ValidManufacturerId(item.ManufacturerId) ||
                string.IsNullOrWhiteSpace(item.OrderNumber) ||
                !keys.Add((item.ManufacturerId, item.OrderNumber.Trim())))
                throw new JsonException("Invalid or duplicate product.");
            products.Add(new(item.ManufacturerId, item.OrderNumber.Trim(), ParseType(item.DeviceType, item.OrderNumber)));
        }
        return products.AsReadOnly();
    }

    public static IReadOnlyList<CatalogTextRule> ReadRules(string json)
    {
        if (JsonSerializer.Deserialize<RuleFile>(json, Options) is not { SchemaVersion: 1 } file)
            throw new JsonException("recognition-rules.json: expected schemaVersion 1.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var terms = new Dictionary<(RuleSpecificity, string), (DeviceType Type, string Id)>();
        var rules = new List<CatalogTextRule>();
        foreach (var rule in file.Rules)
        {
            if (rule == null || !Regex.IsMatch(rule.Id, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]*\z") || !ids.Add(rule.Id))
                throw new JsonException($"recognition-rules.json: invalid or duplicate id '{rule?.Id}'.");
            var location = $"recognition-rules.json: {rule.Id}";
            var type = ParseType(rule.DeviceType, location);
            var specificity = rule.Specificity switch
            {
                "specific" => RuleSpecificity.Specific,
                "general" => RuleSpecificity.General,
                _ => throw new JsonException($"{location}: invalid specificity.")
            };
            if (rule.Keywords.Length == 0) throw new JsonException($"{location}: missing keywords.");
            var keywords = new List<string>();
            foreach (var keyword in rule.Keywords)
            {
                if (keyword == null || !Regex.IsMatch(keyword, @"\A[\p{L}\p{N} \p{Pd}]+\z"))
                    throw new JsonException($"{location}: invalid keyword '{keyword}'.");
                var term = TextDeviceTypeRule.Normalize(keyword);
                if (term.Length == 0) throw new JsonException($"{location}: empty keyword.");
                if (terms.TryGetValue((specificity, term), out var previous) && previous.Type != type)
                    throw new JsonException($"{location}: '{term}' conflicts with {previous.Id}.");
                terms[(specificity, term)] = (type, rule.Id);
                keywords.Add(term);
            }
            rules.Add(new(rule.Id, type, specificity, keywords));
        }
        return rules;
    }
}
