#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

internal sealed class TextDeviceTypeRule : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.Text;

    // Match complete words after normalizing punctuation, including Unicode hyphens.
    private static readonly Regex Separators = new(@"[^\p{L}\p{N}]+");
    internal static string Normalize(string value) => Separators.Replace(value.ToLowerInvariant(), " ").Trim();

    private readonly CatalogTextRule[] specific;
    private readonly CatalogTextRule[] general;

    public TextDeviceTypeRule(IReadOnlyList<CatalogTextRule> rules)
    {
        specific = rules.Where(r => r.Specificity == RuleSpecificity.Specific).ToArray();
        general = rules.Where(r => r.Specificity == RuleSpecificity.General).ToArray();
    }

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context)
    {
        var texts = GetNames(context).OfType<string>()
            .Select(name => " " + Normalize(name) + " ").Distinct().ToArray();
        return Match(texts, specific, DeviceTypeConfidence.High)
            ?? Match(texts, general, DeviceTypeConfidence.Low);
    }

    private static DeviceTypeMatch? Match(string[] texts, CatalogTextRule[] rules,
        DeviceTypeConfidence confidence)
    {
        DeviceTypeMatch? result = null;
        foreach (var rule in rules)
        {
            if (!rule.Keywords.Any(name => texts.Any(text => text.Contains(" " + name + " ")))) continue;
            if (result != null && result.Type != rule.DeviceType) return DeviceTypeMatch.Conflict;
            result = new(rule.DeviceType, confidence);
        }
        return result;
    }

    private static IEnumerable<string?> GetNames(DeviceTypeContext context)
    {
        var (product, programId, applicationIds, applications) = context;
        foreach (var id in applicationIds)
            if (applications.TryGetValue(id, out var app)) yield return app.Name;

        if (product == null) yield break;
        yield return product.Hardware?.Name;
        // EtsCatalogParser may copy the first catalog name into an unnamed product.
        // Do not reintroduce a different variant through that fallback.
        if (product.CatalogItems.FirstOrDefault()?.Name != product.Name)
            yield return product.Name;

        foreach (var item in product.CatalogItems)
        {
            if (programId != null && item.HardwareProgramId != null && item.HardwareProgramId != programId)
                continue;
            yield return item.Name;
            yield return item.Description;
        }
    }
}
