using System;
using KnxHelden.SHES.OpenHab;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public class OpenHabTests
{
    private static readonly SwitchMapping Light = new("light", "LivingLight", "Ceiling light",
        "1/1/1", "1/1/2", "LivingRoom");

    [TestMethod]
    public void GeneratesLinkedConfigurationForEachTarget()
    {
        using var provider = new ServiceCollection().AddOpenHab().BuildServiceProvider();
        var generator = provider.GetRequiredService<IConfigurationGenerator>();
        foreach (var version in new[] { new Version(4, 3), new Version(5, 0) })
        {
            var result = generator.Generate(new(version, "home", "floor",
                [Light, new("fan", "Fan", "Fan", "1/2/1")]));

            Assert.AreEqual(version, result.TargetVersion);
            Assert.AreEqual(new SwitchChannel("light", "1/1/1", "1/1/2"), result.Thing.Channels[0]);
            Assert.IsNull(result.Thing.Channels[1].StateAddress);
            Assert.AreEqual(new SwitchItem("LivingLight", "Ceiling light", "knx:device:home:floor:light"), result.Items[0]);
            Assert.AreEqual(1, result.SemanticModel.Count);
            Assert.AreEqual(new GroupMembership("LivingLight", "LivingRoom"), result.SemanticModel[0]);
        }
    }

    [TestMethod]
    public void RejectsDuplicateChannelOrItemIdentifiers()
    {
        using var provider = new ServiceCollection().AddOpenHab().BuildServiceProvider();
        var generator = provider.GetRequiredService<IConfigurationGenerator>();
        foreach (var duplicate in new[] { Light with { ChannelId = "other" }, Light with { ItemName = "Other" } })
            Assert.ThrowsExactly<ArgumentException>(() =>
                generator.Generate(new(new Version(5, 0), "home", "floor", [Light, duplicate])));
    }
}
