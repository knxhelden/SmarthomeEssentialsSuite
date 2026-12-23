using System.Collections.Generic;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class KnxDeviceTypeResolverTests
{
    private static readonly EtsDevice Device = new("id", "Dimmer", null, null, "p", null, null, null, null);
    private static DeviceTypeContext Context(string? name = null, EtsHardware? hardware = null) =>
        new(Device, new EtsProduct("p", name, null) { Hardware = hardware }, new Dictionary<string, EtsApplication>());

    [TestMethod]
    [DataRow("Schaltaktor", "Switching Actuator", DeviceType.SwitchingActuator)]
    [DataRow("DIMM-Aktor", "Dimming actuator", DeviceType.DimmingActuator)]
    [DataRow("Jalousieaktor 8-fach", "Shutter actuator", DeviceType.BlindActuator)]
    [DataRow("Heizungsaktor", "Heating actuator", DeviceType.HeatingActuator)]
    [DataRow("Analogaktor", "Analog output", DeviceType.AnalogActuator)]
    [DataRow("Binäreingang", "Binary input", DeviceType.BinaryInput)]
    [DataRow("Aktor", "Actuator", DeviceType.OtherActor)]
    [DataRow("Tastsensor 4", "Push-button", DeviceType.Switch)]
    [DataRow("Präsenzmelder", "Motion sensor", DeviceType.MotionDetector)]
    [DataRow("Temperatursensor", "Temperature sensor", DeviceType.OtherSensor)]
    [DataRow("Visualisierung", "Visualization", DeviceType.Visualization)]
    [DataRow("Spannungsversorgung", "Power supply", DeviceType.PowerSupply)]
    [DataRow("Bereichskoppler", "Line coupler", DeviceType.LineAreaCoupler)]
    [DataRow("KNX/IP–Router", "IP Router", DeviceType.IpRouter)]
    [DataRow("IP-Schnittstelle", "IP interface", DeviceType.IpInterface)]
    [DataRow("DALI-Gateway", "DALI gateway", DeviceType.DaliGateway)]
    [DataRow("Gateway", "Modbus gateway", DeviceType.OtherGateway)]
    [DataRow("Wetterstation", "Weather station", DeviceType.WeatherStation)]
    [DataRow("Raumtemperaturregler", "Room temperature controller", DeviceType.RoomTemperatureController)]
    [DataRow("Logikmodul", "Logic module", DeviceType.LogicModule)]
    [DataRow("Kombiaktor", "Multi-function actuator", DeviceType.MultifunctionActuator)]
    [DataRow("RGBW LED-Controller", "LED Controler 4 Ch", DeviceType.LedController)]
    [DataRow("Rauchwarnmelder", "KNX smoke alarm device", DeviceType.SmokeAlarm)]
    [DataRow("Glastaster mit Temperatursensor", "Glass Push-button with temperature sensor", DeviceType.Switch)]
    [DataRow("KNX_Praesenzmelder_01", "Presence detector", DeviceType.MotionDetector)]
    public void RecognizesBothLanguages(string german, string english, DeviceType expected)
    {
        var resolver = new KnxDeviceTypeResolver();
        foreach (var name in new[] { german, english })
        {
            var result = resolver.Resolve(Context(name));
            Assert.AreEqual(expected, result.Type, name);
            Assert.AreEqual(DeviceTypeSource.Text, result.Source);
            Assert.AreEqual(DeviceTypeStatus.Matched, result.Status);
        }
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("Faktor Sensortest Schalterabdeckung")]
    [DataRow("XDimmerPro")]
    [DataRow("Glass LED Indicator")]
    public void IgnoresPartialWordsAndUserNames(string? name)
    {
        var result = new KnxDeviceTypeResolver().Resolve(Context(name));
        Assert.AreEqual(DeviceTypeStatus.NoMatch, result.Status);
        Assert.AreEqual(DeviceType.Unknown, result.Type);
    }

    [TestMethod]
    public void UsesOnlyActiveCatalogAndReferencedApplications()
    {
        var product = new EtsProduct("p", "Dimmer", null)
        {
            CatalogItems = [new("1", "Dimmer", null, null, "off"), new("2", "Gateway", null, null, "on")]
        };
        var apps = new Dictionary<string, EtsApplication>
        {
            ["a"] = new("a", "DALI Gateway", null, null, null, null),
            ["b"] = new("b", "Heating actuator", null, null, null, null)
        };
        var resolver = new KnxDeviceTypeResolver();
        var active = Device with { HardwareProgramId = "on" };
        Assert.AreEqual(DeviceType.OtherGateway, resolver.Resolve(new(active, product, apps)).Type);
        var resolved = resolver.Resolve(new(active with { ApplicationIds = ["missing", "a"] }, product, apps));
        Assert.AreEqual(DeviceType.DaliGateway, resolved.Type);
        Assert.AreEqual(DeviceTypeConfidence.High, resolved.Confidence);
    }

    [TestMethod]
    public void ConflictingCatalogVariantsRequireAnActiveProgram()
    {
        var product = new EtsProduct("p", "Dimmer", null)
        {
            CatalogItems = [new("1", "Dimmer", null, null, "one"), new("2", "Heizungsaktor", null, null, "two")]
        };
        var context = Context() with { Product = product };
        var resolver = new KnxDeviceTypeResolver();
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, resolver.Resolve(context).Status);
        var selected = context with { Device = Device with { HardwareProgramId = "two" } };
        Assert.AreEqual(DeviceType.HeatingActuator, resolver.Resolve(selected).Type);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, resolver.Resolve(context with { Product = null }).Status);
    }

    [TestMethod]
    public void CouplerFlagAloneIsInsufficientAndPowerSupplyOverridesText()
    {
        var resolver = new KnxDeviceTypeResolver();
        var hardware = new EtsHardware("h", null, null, null, null, true, false, false, []);
        Assert.AreEqual(DeviceType.Unknown, resolver.Resolve(Context(null, hardware)).Type);
        Assert.AreEqual(DeviceType.IpRouter, resolver.Resolve(Context(null, hardware with { Name = "IP Router" })).Type);
        var power = resolver.Resolve(Context("Dimmaktor", hardware with { IsPowerSupply = true, IsCoupler = false }));
        Assert.AreEqual(DeviceType.PowerSupply, power.Type);
        Assert.AreEqual(DeviceTypeSource.Hardware, power.Source);
    }

    private sealed record Rule(DeviceTypeSource Source, DeviceType? Type) : IDeviceTypeRule
    {
        public DeviceTypeMatch? Evaluate(DeviceTypeContext context) =>
            Type is null ? null : new(Type.Value, DeviceTypeConfidence.High);
    }

    [TestMethod]
    public void HonorsPriorityAndExplicitUnknownRegardlessOfRegistrationOrder()
    {
        var context = Context("Dimmer");
        var official = new Rule(DeviceTypeSource.OfficialCatalog, DeviceType.Switch);
        var personal = new Rule(DeviceTypeSource.PersonalCatalog, DeviceType.BinaryInput);
        var manual = new Rule(DeviceTypeSource.Manual, DeviceType.Unknown);
        var weaker = new Rule(DeviceTypeSource.CommunicationObjects, DeviceType.OtherSensor);
        Assert.AreEqual(DeviceType.DimmingActuator, new KnxDeviceTypeResolver(weaker, official with { Type = null }).Resolve(context).Type);
        Assert.AreEqual(DeviceType.Switch, new KnxDeviceTypeResolver(official).Resolve(context).Type);
        Assert.AreEqual(DeviceType.BinaryInput, new KnxDeviceTypeResolver(official, personal).Resolve(context).Type);
        var result = new KnxDeviceTypeResolver(official, personal, manual).Resolve(context);
        Assert.AreEqual(DeviceType.Unknown, result.Type);
        Assert.AreEqual(DeviceTypeStatus.Matched, result.Status);
        Assert.AreEqual(DeviceTypeSource.Manual, result.Source);
    }

    [TestMethod]
    public void ConflictsRequireReviewInsteadOfChoosingAWeakerMatch()
    {
        var first = new Rule(DeviceTypeSource.PersonalCatalog, DeviceType.Switch);
        var second = first with { Type = DeviceType.BinaryInput };
        var conflict = new KnxDeviceTypeResolver(first, second).Resolve(Context("Dimmer"));
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, conflict.Status);
        Assert.AreEqual(DeviceType.Unknown, conflict.Type);
        var combined = new KnxDeviceTypeResolver().Resolve(Context("Schaltaktor / Jalousieaktor"));
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, combined.Status);
        Assert.AreEqual(DeviceType.Unknown, combined.Type);
    }
}
