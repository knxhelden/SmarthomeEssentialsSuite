using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private static EtsFile CompleteProject()
    {
        var file = ReadRevision();
        var site = file.Project.Installations.Single();
        var home = FunctionFile("GA-1").Project.Spaces.Single();
        var room = home.Children.Single() with { DeviceIds = [site.Devices.Single().Id] };
        var product = file.Project.Products.Single() with { ManufacturerName = "Vendor", Name = "Dimmaktor" };
        home = home with { Children = [room] };
        return file with { Project = file.Project with
        {
            Id = "ETS-SENTINEL-source", Products = [product], Spaces = [home],
            Installations = [site with { Spaces = [home] }]
        } };
    }

    [TestMethod]
    public async Task ManualProjectNeedsNoImportMetadata()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Number = "01", Name = "Manual" };
        var room = new Room { Name = "Room" };
        room.Children.Add(new Device { Name = "Switch" });
        project.Items.Add(room);
        var site = new KnxInstallation { Name = "KNX", ProjectId = project.Id };
        project.KnxInstallations.Add(site);
        db.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        await repo.SaveFunctionAsync(room.Id, site.Id, null, "Manual light", StandardFunctionType.LightSwitching);
        Assert.AreEqual(StandardFunctionType.LightSwitching, repo.GetFunctions(room.Id).Single().StandardType);
        Assert.AreEqual("Switch", (await repo.GetProjectItemTreeAsync(project.Id, true)).Single().Children.Single().Name);
        Assert.IsFalse(await db.EtsImportMappings.AnyAsync());
        Assert.IsFalse(await db.KnxImportRuns.AnyAsync());
    }

    [TestMethod]
    public async Task ConflictingSourceAbortsCleanupBeforeRemovingColumns()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync(BeforeMappings);
        await InsertRevision(db, ReadRevision(), historical: true);
        await db.Database.MigrateAsync("20261230153000_ExplicitImportMappings");
        await db.Database.ExecuteSqlRawAsync("UPDATE KnxImportRuns SET SourceId='wrong'");
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync());
        Assert.Contains("InvalidImportRelationship", error.Message);
        Assert.AreEqual("wrong", await db.Database.SqlQueryRaw<string>("SELECT SourceId AS Value FROM KnxImportRuns").SingleAsync());
        Assert.AreEqual(2, await db.KnxAssociations.CountAsync());
        await db.Database.ExecuteSqlRawAsync("UPDATE KnxImportRuns SET SourceId=(SELECT ExternalId FROM EtsImportMapping WHERE EntityType='Project')");
        await db.Database.MigrateAsync();
        Assert.AreEqual(2, await db.KnxAssociations.CountAsync());
    }

    [TestMethod]
    public async Task RestartWithoutMappingsSupportsNormalEditingAndIsolatesOtherProject()
    {
        var path = Path.GetTempFileName();
        try
        {
            var commands = new List<string>();
            var options = new DbContextOptionsBuilder<ShesDbContext>();
            ShesDbContext.Configure(options, new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            options.LogTo(commands.Add, [RelationalEventId.CommandExecuted]);
            var file = CompleteProject();
            var other = file with { Project = file.Project with { Name = "Other" } };
            Guid first, second;
            string unchanged;
            await using (var setup = new ShesDbContext(options.Options))
            {
                await setup.Database.MigrateAsync();
                setup.Manufacturers.Add(new Models.Entities.Manufacturer { Name = "Vendor" });
                await setup.SaveChangesAsync();
                first = await InsertRevision(setup, file);
                second = await InsertRevision(setup, other);
                unchanged = KnxRevision.MappingHash(await setup.EtsImportMappings.Where(m => m.ProjectId == second).ToListAsync());
                await setup.EtsImportMappings.Where(m => m.ProjectId == first).ExecuteDeleteAsync();
            }

            await using (var db = new ShesDbContext(options.Options))
            {
                commands.Clear();
                var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
                var root = (await repo.GetProjectItemTreeAsync(first, true)).Single();
                var room = root.Children.Single();
                var device = (Device)room.Children.Single();
                var light = repo.GetFunctions(room.Id).Single(f => f.Name == "Ceiling");
                await repo.SaveFunctionAsync(room.Id, light.InstallationId, light.Id, "Desk", light.StandardType);
                var groups = new GroupAddressRepository(db).Load(first).Single().Children.Single().Children;
                Assert.AreEqual(2, groups.Sum(g => g.Associations.Count()));
                var service = new KnxDeviceTypeSuggestionService(db);
                Assert.AreEqual(DeviceType.DimmingActuator, (await service.SuggestAsync(first)).Single().Recommendation.Type);
                repo.ChangeDeviceType(device.Id, DeviceType.Switch);
                Assert.AreEqual(DeviceTypeSource.PersonalCatalog, (await service.SuggestAsync(first)).Single().Recommendation.Source);
                var catalog = new PersonalCatalog(db);
                Assert.Contains("Vendor", catalog.Export());
                Assert.DoesNotContain("ETS-SENTINEL", catalog.Export());
                await db.ProjectItems.Where(i => i.Id == room.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.Name, "Office"));
                Assert.IsFalse(commands.Any(c => c.Contains("EtsImportMapping") || c.Contains("ETS-SENTINEL")));
            }

            await using var verify = new ShesDbContext(options.Options);
            Assert.AreEqual("Office", (await verify.Rooms.SingleAsync(r => r.ProjectId == first)).Name);
            Assert.AreEqual(DeviceType.Switch, (await verify.Devices.SingleAsync(d => d.ProjectId == first)).Type);
            Assert.AreEqual(2, (await verify.BuildingFunctions.Include(f => f.Bindings).SingleAsync(f => f.Name == "Desk")).Bindings.Count);
            Assert.AreEqual("Kitchen", (await verify.Rooms.SingleAsync(r => r.ProjectId == second)).Name);
            Assert.AreEqual(DeviceType.Unknown, (await verify.Devices.SingleAsync(d => d.ProjectId == second)).Type);
            Assert.AreEqual(unchanged, KnxRevision.MappingHash(await verify.EtsImportMappings.ToListAsync()));
            var blocked = await KnxReimport.PreviewAsync(verify, first, file);
            Assert.IsTrue(blocked.MappingInvalid);
            Assert.IsFalse(blocked.CanApply);
            Assert.IsTrue((await KnxReimport.PreviewAsync(verify, second, other)).Identical);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task DirectUpgradeRemovesSourceCopiesAndPreservesApplicationAndProductLinks()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync(BeforeMappings);
        var file = CompleteProject();
        var project = await InsertRevision(db, file, historical: true);
        await db.Database.ExecuteSqlAsync($$"""
            UPDATE KnxProducts SET ExternalId='ETS-SENTINEL-product', HardwareRefId='ETS-SENTINEL-hardware',
                ManufacturerRefId='ETS-SENTINEL-maker',
                HardwareProgramsJson='[{"Id":"ETS-SENTINEL-hp","ApplicationIds":["ETS-SENTINEL-app"]}]',
                CatalogItemsJson='[{"Id":"ETS-SENTINEL-item","Name":"Model","HardwareProgramId":"ETS-SENTINEL-hp"}]';
            UPDATE KnxParticipants SET ProductId=NULL, ProductRefId='ETS-SENTINEL-product',
                HardwareProgramRefId='ETS-SENTINEL-hp', ApplicationRefIds='["ETS-SENTINEL-app"]';
            UPDATE KnxApplications SET ExternalId='ETS-SENTINEL-app';
            UPDATE BuildingFunctions SET SuggestionKey='ETS-SENTINEL-'||Id;
            UPDATE KnxImportRuns SET Summary='ETS-SENTINEL-log';
            """);
        await db.Database.MigrateAsync();
        var device = await db.KnxParticipants.SingleAsync();
        Assert.AreEqual((await db.KnxProducts.SingleAsync()).Id, device.ProductId);
        Assert.AreEqual((await db.KnxApplications.SingleAsync()).Id, device.ApplicationIds.Single());
        Assert.AreEqual($"{device.ProductId}/0", device.ProgramKey);
        Assert.AreEqual(2, await db.KnxAssociations.CountAsync());
        Assert.AreEqual(project, device.ProjectId);
        Assert.IsTrue(await db.EtsImportMappings.AnyAsync(m => m.ExternalId == "ETS-SENTINEL-source"));
        await using var query = db.Database.GetDbConnection().CreateCommand();
        query.CommandText = """
            SELECT m.name, c.name FROM sqlite_master m, pragma_table_info(m.name) c
            WHERE m.type='table' AND m.name<>'EtsImportMapping' AND c.type='TEXT'
            """;
        var fields = new List<(string Table, string Column)>();
        await using (var reader = await query.ExecuteReaderAsync())
            while (await reader.ReadAsync()) fields.Add((reader.GetString(0), reader.GetString(1)));
        foreach (var (table, column) in fields)
        {
            Assert.IsFalse(column is "ExternalId" or "KnxRefId" or "EtsSpaceKey" or "SourceId" ||
                column.EndsWith("RefId") || column.EndsWith("RefIds"), $"{table}.{column}");
            query.CommandText = $"SELECT count(*) FROM \"{table}\" WHERE instr(\"{column}\", 'ETS-SENTINEL')>0";
            Assert.AreEqual(0L, await query.ExecuteScalarAsync(), $"{table}.{column}");
        }
    }
}
