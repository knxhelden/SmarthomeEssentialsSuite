using System.Collections.Generic;
using System.Linq;
using KnxHelden.SHES.App.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public class LanguageServiceTests
{
    [TestMethod]
    [DataRow("de-AT", "de-DE")]
    [DataRow("en-GB", "en-US")]
    [DataRow("fr-FR", "en-US")]
    public void FirstLaunchUsesSystemLanguageOrEnglishWithoutSaving(string system, string expected)
    {
        var settings = new Dictionary<string, object>();
        var service = new LanguageService(settings, system, tag => Assert.AreEqual(expected, tag));
        Assert.AreEqual(expected, service.Current.Tag);
        Assert.IsEmpty(settings);
    }

    [TestMethod]
    [DataRow("en-US", "Deutsch", "de-DE")]
    [DataRow("de-DE", "English", "en-US")]
    public void SelectionAppliesImmediatelyAndSurvivesRestart(string system, string name, string expected)
    {
        var settings = new Dictionary<string, object>();
        var applied = new List<string>();
        var service = new LanguageService(settings, system, applied.Add);
        service.Select(service.Supported.Single(language => language.NativeName == name));
        Assert.AreEqual(expected, applied.Last());
        var restarted = new LanguageService(settings, system, applied.Add);
        Assert.AreEqual(expected, restarted.Current.Tag);
        CollectionAssert.AreEqual(new[] { system, expected, expected }, applied);
    }
}
