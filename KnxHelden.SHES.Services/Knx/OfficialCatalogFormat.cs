#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

public enum RuleSpecificity { Specific, General }

public sealed record CatalogTextRule(string Id, DeviceType DeviceType, RuleSpecificity Specificity,
    IReadOnlyList<string> Keywords);

/// <summary>Validates the two versioned documents independently, without activating either one.</summary>
public static class OfficialCatalogFormat
{
    private sealed record ProductFile(int SchemaVersion, Product[] Products);
    private sealed record Product(string ManufacturerName, string OrderNumber, string DeviceType);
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

    public static IReadOnlyDictionary<ProductKey, DeviceType> ReadProducts(string json)
    {
        if (JsonSerializer.Deserialize<ProductFile>(json, Options) is not { SchemaVersion: 2 } file)
            throw new JsonException("products.json: expected schemaVersion 2.");

        var products = new Dictionary<ProductKey, DeviceType>();
        for (var i = 0; i < file.Products.Length; i++)
        {
            var item = file.Products[i];
            var key = item == null ? null : ProductKey.Create(item.ManufacturerName, item.OrderNumber);
            if (item == null || key == null)
                throw new JsonException($"products.json: missing product key at products[{i}].");
            var location = $"products.json: {key.ManufacturerName} / {key.OrderNumber}";
            if (!products.TryAdd(key, ParseType(item.DeviceType, location)))
                throw new JsonException($"{location}: duplicate product key.");
        }
        return products;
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
