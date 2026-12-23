#nullable enable
using System.Collections.Generic;
using System.Linq;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

// Declaration order defines precedence. None is only used for the final fallback.
internal enum DeviceTypeSource { None, Manual, PersonalCatalog, OfficialCatalog, Hardware, Text, CommunicationObjects }
internal enum DeviceTypeConfidence { None, Low, High }
internal enum DeviceTypeStatus { NoMatch, Matched, Ambiguous }

internal sealed record DeviceTypeContext(
    EtsDevice Device, EtsProduct? Product, IReadOnlyDictionary<string, EtsApplication> Applications);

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

internal sealed record DeviceTypeResolution(DeviceType Type, DeviceTypeSource Source,
    DeviceTypeConfidence Confidence, DeviceTypeStatus Status);

internal sealed class KnxDeviceTypeResolver
{
    private readonly IGrouping<DeviceTypeSource, IDeviceTypeRule>[] priorities;

    public KnxDeviceTypeResolver(params IDeviceTypeRule[] additionalRules)
    {
        priorities = additionalRules.Append(new HardwareDeviceTypeRule()).Append(new TextDeviceTypeRule())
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

internal sealed class HardwareDeviceTypeRule : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.Hardware;

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context) =>
        context.Product?.Hardware?.IsPowerSupply == true
            ? new(DeviceType.PowerSupply, DeviceTypeConfidence.High)
            : null;
}
