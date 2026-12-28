#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

internal sealed record ObjectEvidence(Guid? Channel, string? Function, string? Name,
    bool? Communication, bool? Write, bool? Transmit);

internal sealed class CommunicationObjectRule : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.CommunicationObjects;

    private enum Function { Unknown, Switch, Dim, Brightness, Move, Stop, Valve, ValveStatus }

    private static Function Classify(ObjectEvidence obj)
    {
        var text = string.IsNullOrWhiteSpace(obj.Function) ? obj.Name : obj.Function;
        if (string.IsNullOrWhiteSpace(text)) return Function.Unknown;
        var normalized = " " + TextDeviceTypeRule.Normalize(text) + " ";
        bool Has(params string[] terms) => terms.Any(t => normalized.Contains(" " + t + " ", StringComparison.Ordinal));

        if (Has("status", "feedback", "rückmeldung", "rueckmeldung"))
            return Has("ventil", "ventilstellung", "stellgröße", "stellgroesse", "valve", "ventilstatus")
                ? Function.ValveStatus : Function.Unknown;
        if (Has("ventilstatus")) return Function.ValveStatus;
        if (Has("stellgröße", "stellgroesse", "ventilstellung", "valve position", "valve control")) return Function.Valve;
        if (Has("auf ab", "hoch runter", "up down", "langzeitbetrieb")) return Function.Move;
        if (Has("stopp", "stop", "step", "kurzzeitbetrieb", "lamellenverstellung")) return Function.Stop;
        if (Has("helligkeitswert", "dimmwert", "absolutes dimmen", "dimmen absolut", "brightness value", "absolute dimming")) return Function.Brightness;
        if (Has("dimmen", "dimming", "dim")) return Function.Dim;
        if (Has("schalten", "switch", "switching", "ein aus", "on off")) return Function.Switch;
        return Function.Unknown;
    }

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context)
    {
        DeviceType? result = null;
        // Never combine unrelated channels or treat a feedback object as a command.
        foreach (var channel in context.Objects.Where(o => o.Channel != null && o.Communication != false)
                     .GroupBy(o => o.Channel))
        {
            var inputs = new HashSet<Function>();
            var outputs = new HashSet<Function>();
            foreach (var obj in channel)
            {
                if (obj.Write == true && obj.Transmit != true) inputs.Add(Classify(obj));
                if (obj.Transmit == true && obj.Write != true) outputs.Add(Classify(obj));
            }

            bool Accept(DeviceType type)
            {
                result ??= type;
                return result == type;
            }

            if (outputs.Contains(Function.Switch) && outputs.Contains(Function.Dim) && !Accept(DeviceType.Switch))
                return DeviceTypeMatch.Conflict;
            if (inputs.Contains(Function.Dim) && (inputs.Contains(Function.Switch) || inputs.Contains(Function.Brightness))
                && !Accept(DeviceType.DimmingActuator)) return DeviceTypeMatch.Conflict;
            if (inputs.Contains(Function.Move) && inputs.Contains(Function.Stop) && !Accept(DeviceType.BlindActuator))
                return DeviceTypeMatch.Conflict;
            if (inputs.Contains(Function.Valve) && outputs.Contains(Function.ValveStatus) && !Accept(DeviceType.HeatingActuator))
                return DeviceTypeMatch.Conflict;
        }
        return result.HasValue ? new(result.Value, DeviceTypeConfidence.Low) : null;
    }
}
