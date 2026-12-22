using System.Linq;
using KnxHelden.SHES.Models.Entities.Knx;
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
    public async Task StandardFunctionsRoundTripAndReuseInstallationTypes()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        await InsertRevision(db, FunctionFile("GA-1"));
        db.ChangeTracker.Clear();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var room = await db.ProjectItems.OfType<Room>().SingleAsync();
        var site = repository.GetInstallations(room.Id).Single();
        var cases = new[]
        {
            ("FT-0", StandardFunctionType.Custom),
            ("FT-1", StandardFunctionType.LightSwitching),
            ("FT-6", StandardFunctionType.LightDimming),
            ("FT-7", StandardFunctionType.SunProtection),
            ("FT-8", StandardFunctionType.HeatingSwitching),
            ("FT-9", StandardFunctionType.HeatingContinuous),
            ("FT-10", StandardFunctionType.SocketSwitching)
        };
        System.Guid? id = null;
        foreach (var (key, type) in cases)
        {
            Assert.AreEqual(type, BuildingFunction.ResolveType(key, null));
            await repository.SaveFunctionAsync(room.Id, site.Id, id, "Local", type);
            var saved = repository.GetFunctions(room.Id).Single(f => f.Name == "Local");
            id ??= saved.Id;
            Assert.AreEqual(id.Value, saved.Id);
            Assert.AreEqual(type, saved.StandardType);
            var entity = await db.BuildingFunctions.AsNoTracking().Include(f => f.FunctionType)
                .SingleAsync(f => f.Id == saved.Id);
            Assert.AreEqual(key, entity.FunctionType.ExternalId);
            Assert.AreEqual(type.ToString(), entity.Kind);
        }
    }

    [TestMethod]
    public async Task UnknownFunctionCanBeRenamedWithoutLosingEtsData()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        await InsertRevision(db, FunctionFile("GA-1"));
        db.ChangeTracker.Clear();
        var original = await db.BuildingFunctions.AsTracking().Include(f => f.FunctionType)
            .SingleAsync(f => f.ExternalId == "F1");
        original.Kind = original.FunctionType.ExternalId = "FT-999";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var room = original.LocationId ?? throw new AssertFailedException("Expected an imported room.");
        var loaded = repository.GetFunctions(room).Single(f => f.Id == original.Id);
        Assert.AreEqual(StandardFunctionType.Custom, loaded.StandardType);
        Assert.AreEqual("Ceiling", loaded.Name);
        await repository.SaveFunctionAsync(room, original.InstallationId, loaded.Id, "Local", loaded.StandardType);
        var saved = await db.BuildingFunctions.Include(f => f.Bindings).SingleAsync(f => f.Id == original.Id);
        Assert.AreEqual("Local", saved.Name);
        Assert.AreEqual("FT-999", saved.Kind);
        Assert.AreEqual(original.FunctionTypeId, saved.FunctionTypeId);
        Assert.AreEqual("F1", saved.ExternalId);
        Assert.AreEqual(2, saved.Bindings.Count);
    }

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
        Assert.AreEqual(new StructureFunction("Ceiling", "Lighting", functions["F1"].Id,
            StandardFunctionType.LightSwitching, functions["F1"].InstallationId), Select(floor).Functions.Single());
        Assert.AreEqual("Wall", Select(room).Functions.Single().Name);
        Assert.IsTrue(Select(new Corridor()).ShowEmptyFunctions);
        Assert.IsFalse(Select(new Device()).IsContainer);
        Assert.IsEmpty(new StructureSelection(null, repository.GetFunctions).Functions);
    }
}
