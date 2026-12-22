using System.Linq;
using KnxHelden.SHES.Knx;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class KnxAnalysisTests
{
    private static EtsComObject Object(int number, int main, int sub, string text, bool output = false) =>
        new($"O{number}", number, "CH", null, text, null, true, null, !output, output, null, null,
            [new(main, sub)], [new($"GA{number}", true, 0)]);

    private static EtsInstallation Site(params EtsComObject[] objects) =>
        new("I", null, null, [], [new EtsDevice("D", "Device", null, null, null, null, 1, 1, 1)
        {
            Objects = objects
        }], [])
        {
            GroupAddresses = objects.Select(o => new EtsGroupAddress($"GA{o.Number}", null, o.Number,
                null, null, o.DatapointTypes)).ToArray()
        };

    private static KnxAnalysis Analyze(params EtsInstallation[] sites) =>
        KnxAnalyzer.Analyze(new EtsProject("P", "Test", 23, [], [], [], []) { Installations = sites });

    [TestMethod]
    public void SeparatesFamiliesAndPreservesCentralCommands()
    {
        var site = Site(Object(1, 1, 1, "Switch") with { Associations = [new("GA1", true, 0), new("Central", false, 1)] },
            Object(2, 1, 1, "Rückmeldung", true), Object(3, 3, 7, "Dim"),
            Object(4, 5, 1, "Brightness"), Object(5, 5, 1, "Position"), Object(6, 1, 8, "Move"),
            Object(7, 9, 1, "Sollwert"), Object(8, 9, 1, "Istwert", true));
        var result = Analyze(site with
        {
            GroupAddresses = [.. site.GroupAddresses, new("Central", null, 20, null, null, [new(1, null)])]
        });
        Assert.IsEmpty(result.Findings);
        Assert.AreEqual(3, result.Suggestions.Count);
        var dim = result.Suggestions.Single(f => f.Kind == KnxFunctionKind.Dimming);
        Assert.AreEqual(5, dim.Signals.Count);
        Assert.AreEqual("GA2", dim.Signals.Single(s => s.Role == KnxSignalRole.SwitchState).AddressId);
        Assert.IsFalse(dim.Signals.Single(s => s.AddressId == "Central").IsSending);
        Assert.AreEqual(2, result.Suggestions.Single(s => s.Kind == KnxFunctionKind.Heating).Signals.Count);
        Assert.AreEqual(2, result.Suggestions.Single(s => s.Kind == KnxFunctionKind.Blinds).Signals.Count);
    }

    [TestMethod]
    public void ReportsTypeAndSizeConflictsWithoutChangingSource()
    {
        var site = Site(Object(1, 1, 1, "Switch"), Object(2, 1, 1, "Switch"),
            Object(3, 3, 7, "Dim") with { BitLength = 8 }, Object(4, 1, 1, "Switch") with { DatapointTypes = [] });
        site = site with
        {
            GroupAddresses = [site.GroupAddresses[0] with { DatapointTypes = [new(1, 11)] },
                site.GroupAddresses[1] with { DatapointTypes = [new(5, 1)] },
                site.GroupAddresses[2], site.GroupAddresses[3]]
        };
        var result = Analyze(site);
        Assert.IsEmpty(result.Suggestions);
        Assert.IsTrue(result.Findings.Select(f => f.Kind).ToHashSet().SetEquals([
            KnxFindingKind.DifferentSubtypes, KnxFindingKind.IncompatibleTypes,
            KnxFindingKind.IncompatibleSize, KnxFindingKind.MissingType]));
        Assert.AreEqual(11, site.GroupAddresses[0].DatapointTypes.Single().Sub);
    }

    [TestMethod]
    public void IsolatesInstallationsAndRejectsDuplicateRoleObjects()
    {
        var site = Site(Object(1, 1, 1, "Switch"), Object(2, 1, 1, "Switch"));
        var result = Analyze(site, Site(Object(1, 1, 1, "Switch")) with { Id = "Other" });
        Assert.AreEqual("Other", result.Suggestions.Single().InstallationId);
        Assert.AreEqual(2, result.Findings.Count(f => f.Kind == KnxFindingKind.AmbiguousSignals));
    }

    [TestMethod]
    public void DoesNotCombineUnknownChannelsOrUseDisabledLinks()
    {
        var result = Analyze(Site(Object(1, 1, 1, "Switch") with { ChannelId = null },
            Object(2, 1, 1, "Feedback", true) with { ChannelId = null },
            Object(3, 1, 8, "Shutter") with { Communication = false },
            Object(4, 1, 8, "Shutter") with { Associations = [] }));
        Assert.AreEqual(KnxSignalRole.Switch, result.Suggestions.Single().Signals.Single().Role);
        Assert.AreEqual(2, result.Signals.Count);
        Assert.AreEqual("GA4", result.Findings.Single(f => f.Kind == KnxFindingKind.UnusedAddress).AddressId);
        Assert.AreEqual("O4", result.Findings.Single(f => f.Kind == KnxFindingKind.UnlinkedObject).ObjectId);
        Assert.AreEqual("O3", result.Findings.Single(f => f.Kind == KnxFindingKind.DisabledCommunication).ObjectId);
    }
}
