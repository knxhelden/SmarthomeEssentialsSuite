using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async Task StructureShowsOnlyActiveFunctionsAtSelectedLocation()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var id = await InsertRevision(db, FunctionFile("GA-1"));
        db.ChangeTracker.Clear();
        var floor = new Floor { ProjectId = id, Name = "Floor" };
        db.ProjectItems.Add(floor);
        var room = await db.ProjectItems.AsTracking().OfType<Room>().SingleAsync();
        room.Parent = floor;
        var functions = await db.BuildingFunctions.AsTracking().ToDictionaryAsync(f => f.ExternalId);
        functions["F1"].LocationId = floor.Id;
        functions["F3"].EtsInactive = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        StructureSelection Select(ProjectItem item) => new(new ObservableProjectItem(item), repository.GetFunctions);
        Assert.AreEqual(new StructureFunction("Ceiling", "Lighting"), Select(floor).Functions.Single());
        Assert.AreEqual("Wall", Select(room).Functions.Single().Name);
        Assert.IsTrue(Select(new Corridor()).ShowEmptyFunctions);
        Assert.IsFalse(Select(new Device()).IsContainer);
        Assert.IsEmpty(new StructureSelection(null, repository.GetFunctions).Functions);
    }
}
