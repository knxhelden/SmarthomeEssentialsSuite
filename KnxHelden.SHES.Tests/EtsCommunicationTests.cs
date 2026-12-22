using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private static MemoryStream CommunicationArchive(string instances, int second = 2306) => Archive(null,
        ("P-0001/project.xml", Metadata("Communication")),
        ("P-0001/0.xml", Xml($"""
            <Project Id="P-0001"><Installations><Installation>
              <Topology><Area Address="1"><Line Address="1">
                <DeviceInstance Id="D" Address="1" ProductRefId="P" Hardware2ProgramRefId="HP2">
                  <GroupObjectTree><Nodes><Node Type="Channel" RefId="CH" GroupObjectInstances="O-1_R-2"/></Nodes></GroupObjectTree>
                  <ComObjectInstanceRefs>{instances}</ComObjectInstanceRefs>
                </DeviceInstance>
              </Line></Area></Topology>
              <GroupAddresses><GroupRanges><GroupRange Id="R" Name="Main">
                <GroupRange Id="S" RangeStart="2304" RangeEnd="2559">
                  <GroupAddress Id="P-0001-0_GA-1" Address="2305" DatapointType="DPST-1-1" Name="Light"/>
                  <GroupAddress Id="P-0001-0_GA-2" Address="{second}"/>
                </GroupRange>
              </GroupRange></GroupRanges></GroupAddresses>
            </Installation></Installations></Project>
            """)),
        ("M-0001/Hardware.xml", Xml(ProductData)),
        ("M-0001/M-0001_A-2.xml", Xml("""
            <ApplicationProgram Id="A2">
              <ComObject Id="A2_O-1" Number="0" ObjectSize="1 Bit" WriteFlag="Enabled" DatapointType="DPT-1"/>
              <ComObjectRef Id="A2_O-1_R-2" RefId="A2_O-1" Text="Relay" WriteFlag="Disabled" DatapointType="DPST-1-1"/>
              <ModuleDef Id="A2_MD-1">
                <ComObject Id="A2_MD-1_O-3" Number="2" BaseNumber="A2_MD-1_A-2" ObjectSize="2 Bytes"/>
                <ComObjectRef Id="A2_MD-1_O-3_R-1" RefId="A2_MD-1_O-3" DatapointType="DPT-9"/>
              </ModuleDef>
              <Allocator Id="A2_L-1" Start="40"/>
              <Argument Id="A2_MD-2_A-1" Allocates="12"/>
              <Module Id="A2_MD-2_M-1"><NumericArg RefId="A2_MD-2_A-1" AllocatorRefId="A2_L-1"/></Module>
              <Allocator Id="A2_MD-2_L-1" Start="0"/>
              <Argument Id="A2_MD-2_SM-1_A-1" Allocates="2"/>
              <Module Id="A2_MD-2_SM-1_M-1"><NumericArg RefId="A2_MD-2_SM-1_A-1"
                  AllocatorRefId="A2_MD-2_L-1" BaseValue="A2_MD-2_A-1"/></Module>
              <ComObject Id="A2_MD-2_O-2" BaseNumber="A2_MD-2_A-1" Number="1"/>
              <ComObject Id="A2_MD-2_SM-1_O-3" BaseNumber="A2_MD-2_SM-1_A-1" Number="1"/>
              <Module Id="A2_MD-1_M-4"><NumericArg RefId="A2_MD-1_A-2" Value="10"/></Module>
            </ApplicationProgram>
            """)),
        ("knx_master.xml", Xml("")));

    [TestMethod]
    public void RepeatedAndNestedModulesUseAllocatedOffsets()
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="MD-2_M-1_MI-2_O-2" Links="GA-1"/>
            <ComObjectInstanceRef RefId="MD-2_M-1_MI-2_SM-1_M-1_MI-2-1-3_SM-1_O-3" Links="GA-2"/>
            """);
        var source = new EtsProjectReader().Read(stream);
        Assert.IsEmpty(source.Warnings);
        var objects = source.Devices.Single().Objects;
        Assert.AreEqual(53, objects[0].Number);
        Assert.AreEqual(57, objects[1].Number);
    }

    private sealed class ImportProgress : System.IProgress<int>
    {
        public System.Collections.Generic.List<int> Steps { get; } = [];
        public void Report(int value) => Steps.Add(value);
    }

    [TestMethod]
    public void ArchiveProgressIncreasesAndLeavesRoomForPersistence()
    {
        using var stream = CommunicationArchive("");
        var progress = new ImportProgress();
        new EtsProjectReader().Read(stream, new EtsImportOptions { Progress = progress });
        Assert.IsTrue(progress.Steps.Count > 2);
        Assert.IsTrue(progress.Steps.SequenceEqual(progress.Steps.Distinct().Order()));
        Assert.AreEqual(60, progress.Steps.Last());
    }

    [TestMethod]
    public async Task RepeatedObjectNumbersPreserveDistinctReferencesAndLinks()
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-1_R-2" WriteFlag="Enabled" Links="GA-1"/>
            <ComObjectInstanceRef RefId="O-1_R-3" Number="0" WriteFlag="Enabled" DatapointType="DPST-1-1" Links="GA-2"/>
            """);
        var source = new EtsProjectReader().Read(stream);
        var objects = source.Devices.Single().Objects;
        Assert.AreEqual(2, objects.Count);
        Assert.IsTrue(objects.All(o => o.Number == 0));
        Assert.IsEmpty(KnxAnalyzer.Analyze(source).Suggestions);
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = KnxProjectMapper.Map(source);
        await new ProjectRepository(NullLogger<ProjectRepository>.Instance, db).CreateAsync(project);
        var stored = await db.KnxComObjects.Include(o => o.Associations).ThenInclude(a => a.GroupAddress)
            .OrderBy(o => o.ExternalId).ToListAsync();
        Assert.AreEqual(2, stored.Count);
        foreach (var obj in objects)
        {
            var row = stored.Single(o => o.ExternalId == obj.Id);
            Assert.AreEqual(0, row.Number);
            Assert.AreEqual(obj.Associations.Single().GroupAddressId, row.Associations.Single().GroupAddress.ExternalId);
        }
        var view = await KnxExplorer.LoadAsync(db, project.Id, key => key);
        Assert.AreEqual(2, view.Search(ExplorerSection.Findings, "", "DuplicateObjectNumber").Count());
        Assert.IsEmpty(view.Search(ExplorerSection.Suggestions, ""));
    }

    [TestMethod]
    public async Task ObjectAndGroupTypesShareCatalogAcrossProjects()
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-1_R-2" ReadFlag="Enabled" Links="GA-1 P-0001-0_GA-2"/>
            <ComObjectInstanceRef RefId="MD-1_M-4_MI-1_O-3_R-1" DatapointType="DPT-9 DPST-9-0 DPST-9-0"/>
            """);
        var source = new EtsProjectReader().Read(stream);
        Assert.IsEmpty(source.Warnings);
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var repository = new ProjectRepository(NullLogger<ProjectRepository>.Instance, db);
        foreach (var name in new[] { "First", "Second" })
            await repository.CreateAsync(KnxProjectMapper.Map(source with { Name = name, Id = name }));

        Assert.AreEqual(8, await db.KnxDpts.CountAsync());
        var obj = await db.KnxComObjects.Include(o => o.Channel).Include(o => o.DatapointTypes)
            .Include(o => o.Associations).ThenInclude(a => a.GroupAddress).ThenInclude(g => g.DatapointTypes)
            .FirstAsync(o => o.Number == 0);
        Assert.AreEqual("CH", obj.Channel.ExternalId);
        Assert.IsFalse(obj.Write);
        Assert.IsTrue(obj.Read);
        Assert.AreEqual("Relay", obj.Name);
        var links = obj.Associations.OrderBy(a => a.SortOrder).ToArray();
        Assert.AreEqual(2, links.Length);
        Assert.IsTrue(links[0].IsSending);
        Assert.AreEqual(2305, links[0].GroupAddress.Address.Value);
        Assert.AreEqual(obj.DatapointTypes.Single().Id, links[0].GroupAddress.DatapointTypes.Single().Id);
        Assert.IsFalse(links[1].IsSending);
        Assert.IsEmpty(links[1].GroupAddress.DatapointTypes);
        Assert.AreEqual(2, await db.KnxGroupRanges.CountAsync(r => r.Parent.ExternalId == "R"));
        var module = await db.KnxComObjects.Include(o => o.DatapointTypes).FirstAsync(o => o.Number == 12);
        Assert.AreEqual(16, module.BitLength);
        Assert.AreEqual(2, module.DatapointTypes.Count);
        Assert.IsTrue(module.DatapointTypes.Any(t => t.Sub == 0));
        Assert.IsTrue(module.DatapointTypes.Any(t => t.Sub == null));
    }

    [TestMethod]
    public void MissingReferencesDoNotPromoteReceiveAddresses()
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-9"/>
            <ComObjectInstanceRef RefId="O-8" Number="4" DatapointType="bad 1.001" Links="GA-9 GA-2"/>
            <ComObjectInstanceRef RefId="O-7" Number="5"><Connectors>
              <Receive GroupAddressRefId="GA-1"/><Send GroupAddressRefId="GA-2"/>
            </Connectors></ComObjectInstanceRef>
            """);
        var source = new EtsProjectReader().Read(stream);
        var objects = source.Devices.Single().Objects;
        Assert.AreEqual(3, source.Warnings.Count);
        Assert.AreEqual(2, objects.Count);
        Assert.AreEqual(new EtsDatapointType(1, 1), objects[0].DatapointTypes.Single());
        Assert.IsFalse(objects[0].Associations.Single().IsSending);
        Assert.IsTrue(objects[1].Associations[1].IsSending);
    }

    [TestMethod]
    public void DuplicateGroupAddressesFailBeforeMapping()
    {
        using var stream = CommunicationArchive("", 2305);
        Assert.ThrowsExactly<EtsImportException>(() => new EtsProjectReader().Read(stream));
    }
}
