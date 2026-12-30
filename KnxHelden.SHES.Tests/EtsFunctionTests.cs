using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private static EtsFile FunctionFile(string address, EtsImportOptions? options = null, bool empty = false)
    {
        var functions = empty ? "" : $"""
            <Function Id="F1" Type="FT-1" Name="Ceiling">
              <GroupAddressRef RefId="{address}" Role="Switch" Name="Command"/>
              <GroupAddressRef RefId="P-0001-0_GA-1" Role="State"/>
            </Function>
            <Function Id="F2" Type="FT-1" Name="Wall"/>
            <Function Id="F3" Type="Custom" Name="Other"/>
            """;
        using var stream = Archive(null,
            ("knx_master.xml", Xml("""<FunctionTypes><FunctionType Id="FT-1" Text="Lighting"/></FunctionTypes>""")),
            ("P-0001/project.xml", Metadata("House")),
            ("P-0001/0.xml", Xml($"""
                <Project Id="P-0001"><Installations><Installation>
                  <Locations><Space Id="B" Type="Building" Name="House">
                    <Space Id="R" Type="Room" Name="Kitchen">{functions}</Space>
                  </Space></Locations>
                  <GroupAddresses><GroupRanges><GroupRange Id="GR">
                    <GroupAddress Id="P-0001-0_GA-1" Address="1" DatapointType="DPST-1-1"/>
                    <GroupAddress Id="P-0001-0_GA-2" Address="2"/>
                  </GroupRange></GroupRanges></GroupAddresses>
                </Installation></Installations></Project>
                """)));
        return new(new EtsProjectReader().Read(stream, options), address);
    }

    [TestMethod]
    public void FunctionReferencesRespectImportOptions()
    {
        var partial = FunctionFile("GA-1", new(true, false)).Project;
        var first = partial.Spaces.Single().Children.Single().Functions.First();
        Assert.AreEqual("Lighting", first.Type?.Name);
        Assert.IsEmpty(first.Bindings);
        Assert.IsEmpty(partial.Warnings);
        Assert.IsEmpty(FunctionFile("GA-1", new(false, true)).Project.Spaces);
        var missing = FunctionFile("GA-99").Project;
        Assert.AreEqual(EtsWarningCode.MissingGroupAddress, missing.Warnings.Single().Code);
        Assert.AreEqual("State", missing.Spaces.Single().Children.Single().Functions.First().Bindings.Single().Role);
    }

    [TestMethod]
    public async Task InitialImportPersistsBindingsAndRetiresMissingFunctions()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = FunctionFile("GA-1");
        var id = await InsertRevision(db, original);
        db.ChangeTracker.Clear();
        var site = await db.KnxInstallations.Include(i => i.Functions).ThenInclude(f => f.Bindings)
            .Include(i => i.FunctionTypes).SingleAsync();
        Assert.AreEqual(2, site.FunctionTypes.Count);
        Assert.AreEqual(3, site.Functions.Count);
        Assert.AreEqual(2, site.Functions.Single(f => f.Name == "Ceiling").Bindings.Count);
        Assert.IsTrue((await KnxReimport.PreviewAsync(db, id, original)).Identical);
        var removed = FunctionFile("removed", empty: true);
        await (await KnxReimport.PreviewAsync(db, id, removed)).ApplyAsync(db);
        Assert.AreEqual(3, await db.BuildingFunctions.CountAsync(f => f.EtsInactive));
        Assert.AreEqual(2, await db.Set<KnxSignalBinding>().CountAsync(b => b.EtsInactive));
    }

    [TestMethod]
    public async Task ReimportTracksFunctionsAndPreservesLocalDecisions()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var original = FunctionFile("GA-1");
        var id = await InsertRevision(db, FunctionFile("GA-1", empty: true));
        var upgrade = await KnxReimport.PreviewAsync(db, id, original);
        Assert.IsFalse(upgrade.Identical);
        await upgrade.ApplyAsync(db);
        db.ChangeTracker.Clear();
        var functions = await db.BuildingFunctions.AsTracking().Include(f => f.FunctionType)
            .Include(f => f.Bindings).ThenInclude(b => b.GroupAddress).ThenInclude(a => a.DatapointTypes)
            .ToDictionaryAsync(f => f.Name);
        var light = functions["Ceiling"];
        Assert.AreEqual(functions["Wall"].FunctionTypeId, light.FunctionTypeId);
        Assert.AreEqual("Lighting", light.FunctionType.Name);
        Assert.AreEqual("Custom", functions["Other"].Kind);
        Assert.AreEqual("Kitchen", (await db.ProjectItems.SingleAsync(x => x.Id == light.LocationId)).Name);
        Assert.AreEqual(2, light.Bindings.Count);
        var command = light.Bindings.Single(b => b.Role == "Switch");
        Assert.AreEqual("Command", command.EtsName);
        Assert.AreEqual(1, command.GroupAddress.DatapointTypes.Single().Main);
        light.Name = "Local";
        light.Status = FunctionStatus.Confirmed;
        await db.SaveChangesAsync();
        await (await KnxReimport.PreviewAsync(db, id, FunctionFile("GA-2"))).ApplyAsync(db);
        db.ChangeTracker.Clear();
        var updated = await db.BuildingFunctions.Include(f => f.Bindings).ThenInclude(b => b.GroupAddress)
            .SingleAsync(f => f.Id == light.Id);
        Assert.AreEqual("Local", updated.Name);
        Assert.AreEqual(FunctionStatus.Confirmed, updated.Status);
        Assert.AreEqual(2, updated.Bindings.Single(b => !b.EtsInactive && b.Role == "Switch").GroupAddress.Address.Value);
        Assert.IsTrue(updated.Bindings.Single(b => b.Id == command.Id).EtsInactive);
        await (await KnxReimport.PreviewAsync(db, id, original)).ApplyAsync(db);
        Assert.IsFalse((await db.Set<KnxSignalBinding>().AsNoTracking().SingleAsync(b => b.Id == command.Id)).EtsInactive);
    }
}
