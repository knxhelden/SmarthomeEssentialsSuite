using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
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
        var middle = main.Children.Single();
        var address = middle.Children.First();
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
