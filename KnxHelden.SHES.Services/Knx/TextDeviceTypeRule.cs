#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Services.Knx;

public sealed record RecognitionRule(string Id, DeviceType Type, bool Specific, string Terms)
{
    public static IEnumerable<RecognitionRule> BuiltIn => TextDeviceTypeRule.Describe();
}

internal sealed class TextDeviceTypeRule : IDeviceTypeRule
{
    public DeviceTypeSource Source => DeviceTypeSource.Text;

    // Match complete words after normalizing punctuation, including Unicode hyphens.
    private static readonly Regex Separators = new(@"[^\p{L}\p{N}]+");
    internal static string Normalize(string value) => Separators.Replace(value.ToLowerInvariant(), " ").Trim();

    private static readonly (DeviceType Type, string[] Names)[] Names =
    [
        (DeviceType.SwitchingActuator, ["schaltaktor", "schalt aktor", "switching actuator", "switch actuator"]),
        (DeviceType.DimmingActuator, ["dimmaktor", "dimm aktor", "dimming actuator", "dimmer"]),
        (DeviceType.BlindActuator, ["jalousieaktor", "jalousie aktor", "rollladenaktor", "rollladen aktor", "rolladenaktor", "shutter actuator", "blind actuator"]),
        (DeviceType.HeatingActuator, ["heizungsaktor", "heizungs aktor", "heizaktor", "heating actuator"]),
        (DeviceType.AnalogActuator, ["analogaktor", "analog aktor", "analogausgang", "analog actuator", "analog output"]),
        (DeviceType.BinaryInput, ["binäreingang", "binär eingang", "tasterschnittstelle", "binary input"]),
        (DeviceType.Switch, ["taster", "schalter", "tastsensor", "glastaster", "push button", "pushbutton", "wall switch"]),
        (DeviceType.MotionDetector, ["präsenzmelder", "praesenzmelder", "präsenz melder", "bewegungsmelder", "bewegungs melder", "presence detector", "motion detector", "motion sensor"]),
        (DeviceType.LedController, ["led controller", "led controler", "ledcontroller"]),
        (DeviceType.SmokeAlarm, ["rauchwarnmelder", "rauchmelder", "rauch warnmelder", "smoke alarm", "smoke detector"]),
        (DeviceType.Visualization, ["visualisierung", "visualization", "visualisation", "touchpanel", "touch panel"]),
        (DeviceType.PowerSupply, ["spannungsversorgung", "spannungs versorgung", "netzteil", "power supply"]),
        (DeviceType.LineAreaCoupler, ["linienkoppler", "linien koppler", "bereichskoppler", "bereichs koppler", "line coupler", "area coupler"]),
        (DeviceType.IpRouter, ["ip router", "iprouter"]),
        (DeviceType.IpInterface, ["ip schnittstelle", "ip interface", "ipinterface"]),
        (DeviceType.DaliGateway, ["dali gateway", "daligateway", "dali 2 gateway"]),
        (DeviceType.WeatherStation, ["wetterstation", "wetter station", "weather station"]),
        (DeviceType.RoomTemperatureController, ["raumtemperaturregler", "raumtemperatur regler", "room temperature controller", "room thermostat"]),
        (DeviceType.LogicModule, ["logikmodul", "logik modul", "logic module"]),
        (DeviceType.MultifunctionActuator, ["multifunktionsaktor", "multifunktions aktor", "kombiaktor", "kombi aktor", "multifunction actuator", "multi function actuator"])
    ];

    private static readonly (DeviceType Type, string[] Names)[] Generic =
    [
        (DeviceType.OtherActor, ["aktor", "actuator"]),
        // A temperature sensor is often a secondary feature of a push button.
        (DeviceType.OtherSensor, ["sensor", "temperatursensor", "helligkeitssensor"]),
        (DeviceType.OtherGateway, ["gateway"])
    ];

    internal static IEnumerable<RecognitionRule> Describe() =>
        Names.Select(r => new RecognitionRule($"builtin.specific.{r.Type}", r.Type, true, string.Join(", ", r.Names)))
            .Concat(Generic.Select(r => new RecognitionRule($"builtin.generic.{r.Type}", r.Type, false, string.Join(", ", r.Names))));

    public DeviceTypeMatch? Evaluate(DeviceTypeContext context)
    {
        var texts = GetNames(context).OfType<string>()
            .Select(name => " " + Normalize(name) + " ").Distinct().ToArray();
        return Match(texts, Names, DeviceTypeConfidence.High)
            ?? Match(texts, Generic, DeviceTypeConfidence.Low);
    }

    private static DeviceTypeMatch? Match(string[] texts, (DeviceType Type, string[] Names)[] rules,
        DeviceTypeConfidence confidence)
    {
        DeviceTypeMatch? result = null;
        foreach (var (type, names) in rules)
        {
            if (!names.Any(name => texts.Any(text => text.Contains(" " + name + " ")))) continue;
            if (result != null && result.Type != type) return DeviceTypeMatch.Conflict;
            result = new(type, confidence);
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
