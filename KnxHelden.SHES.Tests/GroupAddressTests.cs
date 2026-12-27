using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public void GroupAddressDetailsFollowEachSelectionFromTheFirstClick()
    {
        var first = new GroupAddressNode(System.Guid.NewGuid(), "First", "") { IsMainGroup = true };
        var second = new GroupAddressNode(System.Guid.NewGuid(), "Second", "") { IsMainGroup = true };
        var heating = new GroupAddressNode(System.Guid.NewGuid(), "Heating", "");
        var lights = new GroupAddressNode(System.Guid.NewGuid(), "Lights", "");
        var blinds = new GroupAddressNode(System.Guid.NewGuid(), "Blinds", "");
        var light = new GroupAddressNode(System.Guid.NewGuid(), "Light", "", "2/1/1");
        var blind = new GroupAddressNode(System.Guid.NewGuid(), "Blind", "", "2/2/1");
        first.Children.Add(heating);
        second.Children.AddRange([lights, blinds]);
        lights.Children.Add(light);
        blinds.Children.Add(blind);
        blind.Associations.Add("Motor");

        static void Check(GroupAddressNode node, string key, params object[] expected)
        {
            var details = GroupAddressDetails.FromSelection([node]);
            Assert.IsNotNull(details);
            Assert.AreSame(node, details.Node);
            Assert.AreEqual(key, details.HeaderKey);
            CollectionAssert.AreEqual(expected, (System.Collections.ICollection)details.Rows);
        }

        const string middle = "GroupAddresses_Middle";
        const string addresses = "AppNavigation_GroupAddresses/Content";
        Check(first, middle, heating);
        Check(second, middle, lights, blinds);
        Check(first, middle, heating);
        Check(second, middle, lights, blinds);
        Check(lights, addresses, light);
        Check(blinds, addresses, blind);
        Check(blind, "GroupAddresses_Associations", "Motor");
        Assert.IsNull(GroupAddressDetails.FromSelection([]));
    }

    [TestMethod]
    public async Task GroupAddressesListOnlyTheirOwnAndSharedObjects()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-1_R-2" Links="GA-1"/>
            <ComObjectInstanceRef RefId="O-7" Number="5" Links="GA-1 GA-2"/>
            <ComObjectInstanceRef RefId="O-8" Number="4" Links="GA-2"/>
            <ComObjectInstanceRef RefId="O-9" Number="6"/>
            """);
        var id = await InsertRevision(db, new(new Knx.EtsProjectReader().Read(stream), "associations"));
        var addresses = new GroupAddressRepository(db).Load(id).Single().Children.Single().Children;

        var first = addresses.First().Associations;
        var second = addresses.Last().Associations;
        Assert.AreEqual(2, first.Count);
        Assert.AreEqual(2, second.Count);
        StringAssert.Contains(first.Except(second).Single(), "#0");
        StringAssert.Contains(first.Intersect(second).Single(), "#5");
        StringAssert.Contains(second.Except(first).Single(), "#4");
    }

    [TestMethod]
    public void MiddleGroupsIncludeOnlyDirectRangesOfTheSelectedMainGroup()
    {
        var first = new GroupAddressNode(System.Guid.NewGuid(), "First", "") { IsMainGroup = true };
        var second = new GroupAddressNode(System.Guid.NewGuid(), "Second", "") { IsMainGroup = true };
        var lights = new GroupAddressNode(System.Guid.NewGuid(), "Lights", "");
        var blinds = new GroupAddressNode(System.Guid.NewGuid(), "Blinds", "");
        lights.Children.Add(new(System.Guid.NewGuid(), "Nested", ""));
        first.Children.Add(lights);
        first.Children.Add(new(System.Guid.NewGuid(), "Direct", "", "1/1"));
        first.Children.Add(blinds);

        CollectionAssert.AreEqual(new[] { lights, blinds }, first.MiddleGroups);
        Assert.IsEmpty(second.MiddleGroups);
        second.Children.Add(new(System.Guid.NewGuid(), "Direct", "", "2/1"));
        Assert.IsEmpty(second.MiddleGroups);
        Assert.AreEqual(3, first.Children.Count);
    }

    [TestMethod]
    public void MiddleGroupsListOnlyTheirOwnDirectAddresses()
    {
        var first = new GroupAddressNode(System.Guid.NewGuid(), "First", "");
        var second = new GroupAddressNode(System.Guid.NewGuid(), "Second", "");
        var light = new GroupAddressNode(System.Guid.NewGuid(), "Light", "", "1/1/1");
        var dimmer = new GroupAddressNode(System.Guid.NewGuid(), "Dimmer", "", "1/1/2");
        var blind = new GroupAddressNode(System.Guid.NewGuid(), "Blind", "", "1/2/1");
        first.Children.AddRange([light, dimmer, new(System.Guid.NewGuid(), "Nested", "")]);

        CollectionAssert.AreEqual(new[] { light, dimmer }, first.GroupAddresses);
        Assert.IsEmpty(second.GroupAddresses);
        second.Children.Add(blind);
        CollectionAssert.AreEqual(new[] { blind }, second.GroupAddresses);
    }

    [TestMethod]
    public async Task GroupAddressTreeShowsLinksAndPersistsEditsAtEveryLevel()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        using var stream = CommunicationArchive("""<ComObjectInstanceRef RefId="O-1_R-2" Links="GA-1"/>""");
        var id = await InsertRevision(db, new(new Knx.EtsProjectReader().Read(stream), "tree"));
        var repository = new GroupAddressRepository(db);
        Assert.IsEmpty(repository.Load(System.Guid.NewGuid()));
        var main = repository.Load(id).Single();
        Assert.IsTrue(main.IsMainGroup);
        var middle = main.MiddleGroups.Single();
        CollectionAssert.AreEqual(middle.Children, middle.GroupAddresses);
        var address = middle.GroupAddresses.First();
        Assert.AreEqual("Light", address.Name);
        Assert.AreEqual(1, address.Associations.Count);
        Assert.IsEmpty(middle.Children.Last().Associations);
        repository.Save(main, "Main edited", "A");
        repository.Save(middle, "Middle edited", "B");
        repository.Save(address, "Relay edited", "C");
        StringAssert.Contains(middle.Children.First().Label, "Relay edited");

        var root = repository.Load(id).Single();
        var child = root.Children.Single();
        var leaf = child.Children.First();
        Assert.AreEqual(("Main edited", "A"), (root.Name, root.Description));
        Assert.AreEqual(("Middle edited", "B"), (child.Name, child.Description));
        Assert.AreEqual(("Relay edited", "C"), (leaf.Name, leaf.Description));
    }
}
