using System.Linq;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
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
    public void DeviceTypePreparationOnlyUsesTheCurrentProjectsSelection()
    {
        var project = new ObservableProject(new Project { Name = "House" });
        var room = new ObservableProjectItem(new Room { ProjectId = project.Id, Name = "Kitchen" });
        var selection = new StructureSelection(room);
        var preparation = DeviceTypePreparation.Create(project, selection);
        Assert.IsNotNull(preparation);
        Assert.AreEqual(project.Id, preparation.ProjectId);
        Assert.AreSame(selection, preparation.Selection);

        var switched = DeviceTypePreparation.Create(new ObservableProject(), selection);
        Assert.IsNull(switched);
        Assert.IsNull(DeviceTypePreparation.Create(null, selection));
        var wholeProject = DeviceTypePreparation.Create(project, new StructureSelection(null));
        Assert.IsNull(wholeProject);
    }

    [TestMethod]
    [DataRow(DeviceType.Unknown)]
    [DataRow(DeviceType.Switch)]
    [DataRow(DeviceType.DimmingActuator)]
    public async Task ManualTypeSurvivesReimportWithChangedProductName(DeviceType choice)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = ReadRevision();
        var project = original.Project;
        var product = project.Products.Single();
        var initial = project with { Products = [product with { Name = "Dimmaktor" }] };
        var projectId = await InsertRevision(db, original with { Project = initial });
        db.ChangeTracker.Clear();
        var device = await db.Devices.SingleAsync();
        Assert.AreEqual(DeviceType.Unknown, device.Type);
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        repository.ChangeDeviceType(device.Id, choice);
        db.ChangeTracker.Clear();

        var changed = project with { Products = [product with { Name = "Jalousieaktor" }] };
        var plan = await KnxReimport.PreviewAsync(db, projectId, new(changed, "changed-product"));
        await plan.ApplyAsync(db);
        db.ChangeTracker.Clear();
        var saved = await db.Devices.SingleAsync();
        Assert.AreEqual(device.Id, saved.Id);
        Assert.AreEqual(choice, saved.Type);
        Assert.AreEqual(DeviceTypeSource.Manual, saved.TypeSource);
        Assert.AreEqual(DeviceTypeStatus.Matched, saved.TypeStatus);
        Assert.IsNull(saved.TypeConfidence);
    }

    [TestMethod]
    public void PreparationUsesOnlyTheSelectedSubtreeAndProtectsManualUnknown()
    {
        var project = new ObservableProject();
        var room = new ObservableProjectItem(new Room { ProjectId = project.Id, Name = "Kitchen" });
        var cabinet = new ObservableProjectItem(new Cabinet { ProjectId = project.Id });
        room.Children.Add(cabinet);
        var manual = new Device { ProjectId = project.Id, TypeSource = DeviceTypeSource.Manual };
        cabinet.Children.Add(new ObservableProjectItem(manual));
        cabinet.Children.Add(new ObservableProjectItem(new Device { ProjectId = project.Id,
            Type = DeviceType.OtherSensor, TypeSource = DeviceTypeSource.Text, TypeConfidence = DeviceTypeConfidence.Low }));
        room.Children.Add(new ObservableProjectItem(new Device { ProjectId = project.Id, EtsInactive = true }));
        room.Children.Add(new ObservableProjectItem(new Device { ProjectId = System.Guid.NewGuid() }));
        var preparation = DeviceTypePreparation.Create(project, new StructureSelection(room))!;
        var devices = preparation.Collect();
        var branch = DeviceTypePreparation.Filter(devices);
        Assert.AreEqual(2, branch.Total);
        Assert.AreEqual(1, branch.Reviewed);
        Assert.AreEqual(MappingStatus.Uncertain, branch.Selected.Single().Status);
        Assert.HasCount(2, DeviceTypePreparation.Filter(devices, true).Selected);
        var single = DeviceTypePreparation.Create(project, new StructureSelection(cabinet.Children.First()))!;
        Assert.IsEmpty(DeviceTypePreparation.Filter(single.Collect()).Selected);
        Assert.AreEqual(manual.Id, DeviceTypePreparation.Filter(single.Collect(), true).Selected.Single().Id);
        Assert.AreEqual(DeviceType.Unknown, manual.Type);
    }

    [TestMethod]
    public void PreparationProtectsKnownTypesAndIncludesUnresolvedDevices()
    {
        var project = new ObservableProject();
        var room = new ObservableProjectItem(new Room { ProjectId = project.Id });
        Device[] devices =
        [
            new() { Type = DeviceType.Switch },
            new() { Type = DeviceType.PowerSupply, TypeConfidence = DeviceTypeConfidence.High, TypeSource = DeviceTypeSource.Hardware },
            new() { TypeStatus = DeviceTypeStatus.NoMatch },
            new() { TypeStatus = DeviceTypeStatus.Ambiguous }
        ];
        foreach (var device in devices) room.Children.Add(new ObservableProjectItem(device));
        var rows = DeviceTypePreparation.Create(project, new StructureSelection(room))!.Collect();
        var scope = DeviceTypePreparation.Filter(rows);
        Assert.AreEqual(1, scope.Reviewed);
        CollectionAssert.AreEquivalent(new[] { MappingStatus.Open, MappingStatus.Uncertain },
            scope.Selected.Select(d => d.Status).ToArray());
        Assert.HasCount(4, DeviceTypePreparation.Filter(rows, true).Selected);
    }

    [TestMethod]
    public void DeviceTypesKeepTheirStoredValues()
    {
        DeviceType[] expected =
        [
            DeviceType.Unknown, DeviceType.SwitchingActuator, DeviceType.DimmingActuator,
            DeviceType.BlindActuator, DeviceType.HeatingActuator, DeviceType.AnalogActuator,
            DeviceType.BinaryInput, DeviceType.OtherActor, DeviceType.Switch,
            DeviceType.MotionDetector, DeviceType.OtherSensor, DeviceType.Visualization,
            DeviceType.PowerSupply, DeviceType.LineAreaCoupler, DeviceType.IpRouter,
            DeviceType.IpInterface, DeviceType.DaliGateway, DeviceType.OtherGateway,
            DeviceType.WeatherStation, DeviceType.RoomTemperatureController,
            DeviceType.LogicModule, DeviceType.MultifunctionActuator,
            DeviceType.LedController, DeviceType.SmokeAlarm
        ];
        for (var i = 0; i < expected.Length; i++)
            Assert.AreEqual(i, (int)expected[i]);
    }

    [TestMethod]
    public async Task ExtendedDeviceTypesSurviveReload()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projectId = await InsertRevision(db, FunctionFile("GA-1"));
        var device = new Device { ProjectId = projectId, Name = "KNX" };
        db.Add(device);
        await db.SaveChangesAsync();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        foreach (var type in System.Enum.GetValues<DeviceType>().Where(t => t > DeviceType.Visualization))
        {
            repository.ChangeDeviceType(device.Id, type);
            db.ChangeTracker.Clear();
            var saved = await db.ProjectItems.OfType<Device>().SingleAsync(p => p.Id == device.Id);
            Assert.AreEqual(type, saved.Type);
        }
    }

    [TestMethod]
    public void StructureDeviceRowsShareTheirTreeItemsAndTrackTypeChanges()
    {
        var root = new ObservableProjectItem(new Building());
        var room = new ObservableProjectItem(new Room());
        root.Children.Add(room);
        room.Children.Add(new ObservableProjectItem(new Device { Name = "First" }));
        room.Children.Add(new ObservableProjectItem(new Device { Name = "Second" }));

        var rows = new StructureSelection(root).Devices;
        Assert.AreSame(room, rows[1].Location);
        Assert.AreSame(room.Children[0], rows[0].Item);
        Assert.AreSame(room.Children[1], rows[1].Item);
        var original = rows[0].Device.Type;
        rows[1].Item.DeviceDetails.Type = Models.Enumerations.DeviceType.Switch;
        Assert.AreEqual(original, rows[0].Device.Type);
        Assert.AreEqual(Models.Enumerations.DeviceType.Switch, rows[1].Device.Type);
        Assert.AreEqual(Models.Enumerations.DeviceType.Switch, new StructureSelection(room).Devices[1].Device.Type);
    }

    [TestMethod]
    public async Task StructureTypesRespectHierarchyAndPreserveReferences()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projectId = await InsertRevision(db, FunctionFile("GA-1"));
        var building = new Building { ProjectId = projectId, Name = "Building" };
        var room = new Room { ProjectId = projectId, Name = "Office", Parent = building, Description = "Keep" };
        var device = new Device { ProjectId = projectId, Name = "Device", Parent = room, EtsInactive = true };
        db.Add(device);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        CollectionAssert.AreEquivalent(new[] { typeof(Room), typeof(Stair) }, repository.GetContainerTypes(room).ToArray());
        Assert.Throws<System.InvalidOperationException>(() => repository.ChangeContainerType(room.Id, typeof(Floor)));
        var stair = repository.ChangeContainerType(room.Id, typeof(Stair));
        Assert.IsInstanceOfType<Stair>(stair);
        Assert.AreEqual("Keep", stair.Description);
        Assert.AreEqual(building.Id, stair.ParentId);
        repository.ChangeDeviceType(device.Id, Models.Enumerations.DeviceType.Switch);
        db.ChangeTracker.Clear();
        var saved = await db.ProjectItems.OfType<Device>().SingleAsync(p => p.Id == device.Id);
        Assert.AreEqual(stair.Id, saved.ParentId);
        Assert.AreEqual(Models.Enumerations.DeviceType.Switch, saved.Type);
    }

    [TestMethod]
    public async Task CustomFunctionAppearsInEmptyContainerAndSurvivesReload()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projectId = await InsertRevision(db, FunctionFile("GA-1"));
        var floor = new Floor { ProjectId = projectId, Name = "Floor" };
        db.ProjectItems.Add(floor);
        await db.SaveChangesAsync();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var node = new ObservableProjectItem(floor);
        Assert.IsTrue(new StructureSelection(node, repository.GetFunctions).ShowEmptyFunctions);
        var site = repository.GetInstallations(floor.Id).Single();
        await Assert.ThrowsAsync<System.ArgumentException>(() =>
            repository.SaveFunctionAsync(floor.Id, site.Id, null, "   ", StandardFunctionType.Custom));
        await repository.SaveFunctionAsync(floor.Id, site.Id, null, "  Local  ", StandardFunctionType.Custom);
        var selection = new StructureSelection(node, repository.GetFunctions);
        var function = selection.Functions.Single();
        Assert.AreEqual("Local", function.Name);
        Assert.AreEqual(StandardFunctionType.Custom, function.StandardType);
        Assert.AreSame(function, node.TreeChildren.Single());
        db.ChangeTracker.Clear();
        Assert.AreEqual(function, (await repository.GetProjectFunctionsAsync(projectId))[floor.Id].Single());
    }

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
            var description = $"Local\n{key}";
            await repository.SaveFunctionAsync(room.Id, site.Id, id, "Local", type, description);
            var saved = repository.GetFunctions(room.Id).Single(f => f.Name == "Local");
            Assert.AreEqual(description, saved.Description);
            var tree = await repository.GetProjectFunctionsAsync(site.ProjectId);
            Assert.AreEqual(saved, tree[room.Id].Single(f => f.Id == saved.Id));
            id ??= saved.Id;
            Assert.AreEqual(id.Value, saved.Id);
            Assert.AreEqual(type, saved.StandardType);
            var entity = await db.BuildingFunctions.AsNoTracking().Include(f => f.FunctionType)
                .SingleAsync(f => f.Id == saved.Id);
            Assert.AreEqual(key, entity.FunctionType.ExternalId);
            Assert.AreEqual(type.ToString(), entity.Kind);
        }
        await repository.SaveFunctionAsync(room.Id, site.Id, id, "Renamed", cases.Last().Item2, "");
        Assert.IsNull(repository.GetFunctions(room.Id).Single(f => f.Name == "Renamed").Description);
    }

    [TestMethod]
    public async Task UnknownFunctionCanBeRenamedWithoutLosingEtsData()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        await InsertRevision(db, FunctionFile("GA-1"));
        db.ChangeTracker.Clear();
        var original = await db.BuildingFunctions.AsTracking().Include(f => f.FunctionType)
            .SingleAsync(f => f.Name == "Ceiling");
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
        Assert.IsNull(saved.ExternalId);
        Assert.IsTrue(await db.EtsImportMappings.AnyAsync(m => m.EntityId == saved.Id && m.ExternalId == "F1"));
        Assert.AreEqual(2, saved.Bindings.Count);
    }

    [TestMethod]
    public async Task DeleteFunctionAndRoomRemovesOnlyTheirFunctions()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        await InsertRevision(db, FunctionFile("GA-1"));
        db.ChangeTracker.Clear();
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var room = await db.ProjectItems.OfType<Room>().SingleAsync();
        var functions = repository.GetFunctions(room.Id);
        var first = functions.Single(f => f.Name == "Ceiling");
        Assert.IsFalse(await repository.DeleteFunctionAsync(System.Guid.NewGuid(), first.Id));
        Assert.IsTrue(await repository.DeleteFunctionAsync(room.Id, first.Id));
        Assert.IsFalse(await db.BuildingFunctions.AnyAsync(f => f.Id == first.Id));
        Assert.AreEqual(functions.Count - 1, repository.GetFunctions(room.Id).Count);

        await repository.DeleteAsync(room);
        var ids = functions.Select(f => f.Id).ToArray();
        Assert.IsFalse(await db.BuildingFunctions.AnyAsync(f => ids.Contains(f.Id)));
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
        var functions = await db.BuildingFunctions.AsTracking().ToDictionaryAsync(f => f.Name);
        functions["Ceiling"].LocationId = floor.Id;
        functions["Other"].EtsInactive = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var lookup = await repository.GetProjectFunctionsAsync(id);
        var node = new ObservableProjectItem(room);
        node.SetFunctions(lookup[room.Id].ToArray());
        var leaf = (StructureFunction)node.TreeChildren.Single();
        Assert.AreEqual("Wall", leaf.Name);
        Assert.IsNull(leaf.TreeChildren);
        Assert.AreNotEqual(node.Icon, leaf.Icon);
        Assert.AreNotEqual(new ObservableProjectItem(new Device()).Icon, leaf.Icon);
        Assert.AreEqual("Ceiling", lookup[floor.Id].Single().Name);

        var children = node.TreeChildren;
        db.BuildingFunctions.Add(new BuildingFunction
        {
            ProjectId = id, InstallationId = functions["Ceiling"].InstallationId,
            LocationId = room.Id, Name = "Custom", Kind = "Custom"
        });
        await db.SaveChangesAsync();
        var refreshed = new StructureSelection(node, repository.GetFunctions);
        Assert.AreSame(children, node.TreeChildren);
        CollectionAssert.AreEqual(new[] { "Custom", "Wall" }, children.Select(c => c.Name).ToArray());
        CollectionAssert.AreEqual(refreshed.Functions.ToArray(), children.OfType<StructureFunction>().ToArray());
        Assert.IsEmpty(node.Children);
        var device = new ObservableProjectItem(new Device());
        node.Children.Add(device);
        Assert.AreSame(device, children.First());
        node.Children.Remove(device);
        Assert.HasCount(2, children);

        StructureSelection Select(ProjectItem item) => new(new ObservableProjectItem(item), repository.GetFunctions);
        Assert.AreEqual(new StructureFunction("Ceiling", "Lighting", functions["Ceiling"].Id,
            StandardFunctionType.LightSwitching, functions["Ceiling"].InstallationId), Select(floor).Functions.Single());
        Assert.AreEqual("Wall", Select(room).Functions.Last().Name);
        Assert.IsTrue(Select(new Corridor()).ShowEmptyFunctions);
        Assert.IsFalse(Select(new Device()).IsContainer);
        Assert.IsEmpty(new StructureSelection(null, repository.GetFunctions).Functions);
    }
}
