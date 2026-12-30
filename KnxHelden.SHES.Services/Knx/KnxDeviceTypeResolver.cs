#nullable enable
using System.Collections.Generic;
using System.Linq;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

internal sealed record DeviceTypeContext(EtsProduct? Product, string? HardwareProgramId,
    IReadOnlyList<string> ApplicationIds, IReadOnlyDictionary<string, EtsApplication> Applications)
{
    public ProductKey? Key { get; init; } = ProductKey.Create(Product?.ManufacturerName, Product?.OrderNumber);
    public IEnumerable<ObjectEvidence> Objects { get; init; } = [];
}

internal sealed record DeviceTypeMatch(DeviceType Type, DeviceTypeConfidence Confidence)
{
    public bool IsAmbiguous { get; private init; }
    public static readonly DeviceTypeMatch Conflict = new(DeviceType.Unknown, DeviceTypeConfidence.None) { IsAmbiguous = true };
}

internal interface IDeviceTypeRule
{
    DeviceTypeSource Source { get; }
    // null means no evidence. A manual Unknown is an explicit choice.
    DeviceTypeMatch? Evaluate(DeviceTypeContext context);
}

public sealed record DeviceTypeResolution(DeviceType Type, DeviceTypeSource Source,
    DeviceTypeConfidence Confidence, DeviceTypeStatus Status);

internal sealed class KnxDeviceTypeResolver
{
    private readonly IGrouping<DeviceTypeSource, IDeviceTypeRule>[] priorities;

    public KnxDeviceTypeResolver(params IDeviceTypeRule[] additionalRules)
        : this(OfficialCatalog.Baseline, additionalRules) { }

    internal KnxDeviceTypeResolver(OfficialCatalog catalog, params IDeviceTypeRule[] additionalRules)
        : this(catalog, catalog.Products, additionalRules) { }

    internal KnxDeviceTypeResolver(OfficialCatalog catalog, IReadOnlyDictionary<ProductKey, DeviceType> products,
        params IDeviceTypeRule[] additionalRules)
    {
        priorities = additionalRules.Append(new OfficialProductRule(products)).Append(new HardwareDeviceTypeRule()).Append(catalog.Text)
            .Append(new CommunicationObjectRule())
            .GroupBy(rule => rule.Source).OrderBy(group => group.Key).ToArray();
    }

    public DeviceTypeResolution Resolve(DeviceTypeContext context)
    {
        foreach (var group in priorities)
        {
            DeviceTypeMatch? best = null;
            foreach (var rule in group)
            {
                var match = rule.Evaluate(context);
                if (match is null) continue;
                if (match.IsAmbiguous || (best != null && best.Type != match.Type))
                    return new(DeviceType.Unknown, group.Key, DeviceTypeConfidence.None, DeviceTypeStatus.Ambiguous);
                if (best == null || match.Confidence > best.Confidence) best = match;
            }
            if (best != null)
                return new(best.Type, group.Key, best.Confidence, DeviceTypeStatus.Matched);
        }
        return new(DeviceType.Unknown, DeviceTypeSource.None, DeviceTypeConfidence.None, DeviceTypeStatus.NoMatch);
    }
}

internal sealed class PersonalCatalogRule(IReadOnlyDictionary<ProductKey, DeviceType?> entries) : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.PersonalCatalog;

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context)
    {
        if (context.Key == null || !entries.TryGetValue(context.Key, out var type)) return null;
        return type is { } known && known != DeviceType.Unknown && System.Enum.IsDefined(known)
            ? new(known, DeviceTypeConfidence.High)
            : DeviceTypeMatch.Conflict;
    }
}

internal sealed class HardwareDeviceTypeRule : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.Hardware;

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context) =>
        context.Product?.Hardware?.IsPowerSupply == true
            ? new(DeviceType.PowerSupply, DeviceTypeConfidence.High)
            : null;
}
