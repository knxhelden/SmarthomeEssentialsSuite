using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async Task CatalogNamesComeFromMatchingProductAndStayOutOfBackup()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var product = file.Project.Products.Single() with { Name = "Testprodukt", ManufacturerName = "Testfirma" };
        await InsertRevision(db, file with { Project = file.Project with { Products = [product] } });
        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        repo.ChangeDeviceType((await db.Devices.SingleAsync()).Id, DeviceType.Switch);
        var catalog = new PersonalCatalog(db);
        var entry = catalog.Read().Single();
        var lookup = catalog.LoadNames();
        Assert.AreEqual(new PersonalCatalog.Names("Testfirma", "Testprodukt"), lookup(entry));
        Assert.IsNull(lookup(entry with { OrderNumber = "Other" }).Product);
        Assert.DoesNotContain("Testprodukt", catalog.Export());
        Assert.DoesNotContain("Testfirma", catalog.Export());
    }

    [TestMethod]
    public async Task CatalogDeletionAffectsOnlyFutureSuggestionsAndBackupRestoresExactKey()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var file = ReadRevision();
        var product = file.Project.Products.Single() with { Name = "Dimmaktor" };
        file = file with { Project = file.Project with { Products = [product] } };
        var project = await InsertRevision(db, file);
        var id = (await db.Devices.SingleAsync()).Id;
        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        repo.ChangeDeviceType(id, DeviceType.Switch);
        var catalog = new PersonalCatalog(db);
        var service = new KnxDeviceTypeSuggestionService(db);
        var open = (await service.SuggestAsync(project)).Single();
        var backup = catalog.Export();
        catalog.Delete(catalog.Read().Single());
        Assert.AreEqual(DeviceTypeSource.Text, (await service.SuggestAsync(project)).Single().Recommendation.Source);
        Assert.AreEqual(DeviceTypeSource.PersonalCatalog, open.Recommendation.Source);
        Assert.AreEqual(DeviceType.Switch, (await db.Devices.SingleAsync()).Type);
        db.ChangeTracker.Clear();
        catalog.Apply(catalog.Preview(backup));
        Assert.AreEqual(backup, catalog.Export());
        Assert.AreEqual(open, (await service.SuggestAsync(project)).Single());
        Assert.IsEmpty(catalog.Preview(backup));

        catalog.Resolve(catalog.Read().Single(), DeviceType.BinaryInput);
        var changes = catalog.Preview(backup);
        Assert.AreEqual(DeviceType.Switch, changes.Single().Incoming.Type);
        Assert.AreEqual(DeviceType.BinaryInput, catalog.Read().Single().Type);
        catalog.Apply(changes);
        Assert.AreEqual(backup, catalog.Export());
    }

    [TestMethod]
    [DataRow(DeviceType.OtherSensor)]
    [DataRow(null)]
    public async Task EditedJsonOnlyReplacesTypeAfterConfirmation(DeviceType? original)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        var rule = new CatalogEntry("M-0008", "2104 xx", original);
        catalog.Apply([new(null, rule)]);
        var backup = catalog.Export();
        var edited = backup.Replace(original == null ? "null" : "\"OtherSensor\"", "\"Switch\"");

        var preview = catalog.Preview(edited);
        Assert.AreEqual(rule, preview.Single().Before);
        Assert.AreEqual(DeviceType.Switch, preview.Single().Incoming.Type);
        Assert.AreEqual(backup, catalog.Export());

        catalog.Apply(catalog.Preview(edited));
        Assert.AreEqual(edited, catalog.Export());
        Assert.IsEmpty(catalog.Preview(edited));
    }

    [TestMethod]
    public async Task InvalidPersonalImportsLeaveRulesUntouched()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        var entry = new CatalogEntry("M-01", "001", DeviceType.Switch);
        catalog.Apply([new(null, entry)]);
        var backup = catalog.Export();
        foreach (var invalid in new[] { "{", "null", """{"recognitionRules":[]}""",
            backup.Replace("Switch", "Unknown"), backup.Replace("Switch", "Invalid"),
            backup.Replace("001", " "), backup.Replace("\"OrderNumber\"", "\"Variant\""),
            backup.Replace("\"Rules\": [", "\"Rules\": [null,"),
            backup.Replace("\"PersonalCatalogVersion\": 2", "\"PersonalCatalogVersion\": 3") })
            Assert.Throws<JsonException>(() => catalog.Preview(invalid));
        Assert.AreEqual(backup, catalog.Export());
    }

    [TestMethod]
    public async Task ArticleMigrationMergesVariantsAndPreservesConflicts()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync("20261227123919_PersonalProductCatalog");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO PersonalProductRules (ManufacturerId, OrderNumber, Variant, Type) VALUES
            ('M1','001','a',8), ('M1','001','b',8), ('M2','001','a',6),
            ('M1','1','a',8), ('M1','1','b',6),
            ('M1','2','a',NULL), ('M1','2','b',8);
            """);
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        CollectionAssert.AreEqual(new CatalogEntry[] {
            new("M1", "001", DeviceType.Switch), new("M1", "1", null),
            new("M1", "2", null), new("M2", "001", DeviceType.BinaryInput)
        }, catalog.Read());
        Assert.DoesNotContain("Variant", catalog.Export());
        Assert.AreEqual(0, await db.Database.SqlQueryRaw<int>(
            """SELECT COUNT(*) AS "Value" FROM pragma_table_info('PersonalProductRules') WHERE name='Variant'""").SingleAsync());
    }

    [TestMethod]
    public async Task OldBackupsMergeByArticleBeforeImport()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var catalog = new PersonalCatalog(db);
        const string backup = """
            {"PersonalCatalogVersion":1,"Rules":[
              {"ManufacturerId":"M1","OrderNumber":"001","Variant":{"Product":"A"},"Type":"Switch"},
              {"ManufacturerId":"M1","OrderNumber":"001","Variant":{"Product":"B"},"Type":"Switch"}]}
            """;
        Assert.IsNull(catalog.Preview(backup.Replace(
            "\"B\"},\"Type\":\"Switch\"", "\"B\"},\"Type\":\"BinaryInput\"")).Single().Incoming.Type);
        catalog.Apply(catalog.Preview(backup));
        Assert.AreEqual(new CatalogEntry("M1", "001", DeviceType.Switch), catalog.Read().Single());
        Assert.DoesNotContain("Variant", catalog.Export());
    }
}
