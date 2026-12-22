using System;
using System.Threading.Tasks;
using System.Linq;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.ProjectItems;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class DatabaseTests
{
    internal static async Task<ShesDbContext> OpenDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<ShesDbContext>();
        ShesDbContext.Configure(options, "Data Source=:memory:");
        var db = new ShesDbContext(options.Options);
        await db.Database.OpenConnectionAsync();
        return db;
    }

    [TestMethod]
    public async Task DeleteBranchPreservesSiblingAndSupportsEmptyRoots()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "House", Number = "01" };
        var floor = new Floor { Name = "Ground" };
        var room = new Room { Name = "Kitchen" };
        room.Children.Add(new Device { Name = "Switch" });
        room.Children.Add(new Device { Name = "Hidden", EtsInactive = true });
        floor.Children.Add(room);
        var sibling = new Floor { Name = "Upper" };
        sibling.Children.Add(new Device { Name = "Sensor" });
        var building = new Building { Name = "Home" };
        building.Children.Add(floor);
        building.Children.Add(sibling);
        project.Items.Add(building);
        db.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        IProjectItemRepository repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        IProjectItemService service = new ProjectItemService(new(), NullLogger<ProjectItemService>.Instance, repository);
        var visibleTree = await repository.GetProjectItemTreeAsync(project.Id, false);
        var selected = visibleTree.Single().Children.Single(item => item.Id == floor.Id);
        Assert.IsTrue(await service.DeleteAsync(new ObservableProjectItem(selected)));
        db.ChangeTracker.Clear();
        var root = (await repository.GetProjectItemTreeAsync(project.Id, true)).Single();
        var upper = root.Children.Single();
        Assert.AreEqual(sibling.Id, upper.Id);
        Assert.AreEqual(3, await db.ProjectItems.CountAsync());
        await repository.DeleteAsync(upper.Children.Single());
        await repository.DeleteAsync(upper);
        await repository.DeleteAsync(root);
        Assert.AreEqual(0, await db.ProjectItems.CountAsync());
        Assert.AreEqual(1, await db.Projects.CountAsync());
    }

    [TestMethod]
    public async Task FreshDatabaseCanBeMigratedTwice()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();

        Assert.IsFalse(db.Database.HasPendingModelChanges());
        Assert.IsEmpty(await db.Database.GetPendingMigrationsAsync());
        Assert.AreEqual(2, await db.Manufacturers.CountAsync());
    }

    [TestMethod]
    public async Task MigrationPreservesExistingCabinetAndAllowsOrderNumber()
    {
        await using var db = await OpenDatabaseAsync();
        await db.GetService<IMigrator>().MigrateAsync("20250403123540_Initial");
        var project = Guid.NewGuid();
        var building = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Projects (Id, Name, Number, State) VALUES ({project}, 'Test', '1', 0)");
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id, Name) VALUES ({building}, 'Haus')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Buildings (Id, ProjectId) VALUES ({building}, {project})");
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id, Name, ParentId) VALUES ({id}, 'UV01', {building})");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Cabinets (Id) VALUES ({id})");

        await db.Database.MigrateAsync();
        var cabinet = await db.Cabinets.SingleAsync();
        Assert.AreEqual(id, cabinet.Id);
        Assert.AreEqual("UV01", cabinet.Name);
        Assert.IsNull(cabinet.OrderNumber);

        cabinet.OrderNumber = "1234";
        db.Update(cabinet);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.AreEqual("1234", (await db.Cabinets.SingleAsync()).OrderNumber);
    }

    [TestMethod]
    public async Task FailedWriteDoesNotAffectNextProject()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projects = new Repository<Project>(NullLogger<Repository<Project>>.Instance, db);
        await Assert.ThrowsExactlyAsync<DbUpdateException>(() =>
            projects.CreateAsync(new Project { Name = "Missing number" }));
        await projects.CreateAsync(new Project { Name = "Valid", Number = "01" });
        Assert.AreEqual("Valid", (await db.Projects.SingleAsync()).Name);
    }

    [TestMethod]
    public async Task NestedProjectTreeLoadsEachCabinetOnce()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "Test", Number = "01" };
        var building = new Building { Name = "House" };
        var room = new Room { Name = "Garage", ProjectId = project.Id };
        building.Children.Add(room);
        for (int i = 0; i < 2; i++)
        {
            var cabinet = new Cabinet { Name = "Distribution", ProjectId = project.Id };
            cabinet.Children.Add(new Device { Name = "Switch", ProjectId = project.Id });
            room.Children.Add(cabinet);
        }
        project.Items.Add(building);
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        foreach (var includeDevices in new[] { true, false, true })
        {
            var roots = await repository.GetProjectItemTreeAsync(project.Id, includeDevices);
            var cabinets = roots.Single().Children.Single().Children;
            Assert.HasCount(2, cabinets);
            Assert.AreEqual(2, cabinets.Select(x => x.Id).Distinct().Count());
            foreach (var cabinet in cabinets)
                Assert.HasCount(includeDevices ? 1 : 0, cabinet.Children);
        }
    }

    [TestMethod]
    public async Task StructureSelectionUsesOnlyDescendantsAndReloadsSavedProperties()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "Test", Number = "01" };
        var building = new Building { Name = "House" };
        var cabinet = new Cabinet { Name = "Panel" };
        cabinet.Children.Add(new Device { Name = "Switch" });
        building.Children.Add(cabinet);
        building.Children.Add(new Device { Name = "Sensor" });
        project.Items.Add(building);
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var root = new ObservableProjectItem((await repository.GetProjectItemTreeAsync(project.Id, true)).Single());
        var selection = new StructureSelection(root);
        Assert.HasCount(2, selection.Devices);
        Assert.IsFalse(selection.ShowCabinet);
        var panel = root.Children.Single(child => child.entity is Cabinet);
        Assert.AreSame(panel, selection.Devices.Single(row => row.Device.ProjectItem.Name == "Switch").Location);
        Assert.HasCount(1, new StructureSelection(panel).Devices);
        Assert.IsEmpty(new StructureSelection(panel.Children.Single()).Devices);
        var empty = new StructureSelection(new ObservableProjectItem(new Cabinet()));
        Assert.IsTrue(empty.ShowCabinet);
        Assert.IsEmpty(empty.Devices);
        Assert.IsEmpty(new StructureSelection(null).Devices);

        var target = await repository.GetByIdAsync(panel.Id);
        target.Name = "Main panel";
        target.Description = "Ground floor";
        await repository.UpdateAsync(target);
        db.ChangeTracker.Clear();
        var saved = (await repository.GetProjectItemTreeAsync(project.Id, true)).Single().Children.OfType<Cabinet>().Single();
        Assert.AreEqual("Main panel", saved.Name);
        Assert.AreEqual("Ground floor", saved.Description);
    }

    [TestMethod]
    public async Task ProjectTreeCanExcludeDeviceProxies()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "Test", Number = "01" };
        var building = new Building { Name = "House" };
        building.Children.Add(new Device { Name = "Switch" });
        project.Items.Add(building);
        project.Items.Add(new Device { Name = "Unassigned" });
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var full = await repository.GetProjectItemTreeAsync(project.Id, true);
        Assert.HasCount(2, full);
        Assert.AreEqual("Switch", full.OfType<Building>().Single().Children.Single().Name);
        var filtered = await repository.GetProjectItemTreeAsync(project.Id, false);
        Assert.IsEmpty(filtered.Single().Children);
    }

    [TestMethod]
    public async Task RepositorySortsProjectsAndDeletesOnlySelectedProject()
    {
        await using var db = await OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projects = new Repository<Project>(NullLogger<Repository<Project>>.Instance, db);
        var first = new Project { Name = "B", Number = "01" };
        var second = new Project { Name = "A", Number = "02" };
        await projects.CreateAsync(first);
        await projects.CreateAsync(second);
        db.ChangeTracker.Clear();

        var sorted = await projects.GetAllAsync(nameof(Project.Name));
        Assert.AreEqual(second.Id, sorted[0].Id);
        await projects.DeleteAsync(sorted[0]);
        Assert.AreEqual(first.Id, (await db.Projects.SingleAsync()).Id);
    }
}
