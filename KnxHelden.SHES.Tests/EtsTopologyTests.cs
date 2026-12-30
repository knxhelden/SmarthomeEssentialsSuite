using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Extensions.Logging.Abstractions;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private const string Site = """
        <Project Id="P-0001"><Installations><Installation InstallationId="0" Name="Home" DefaultLine="L">
        <Topology>
          <Area Address="0" Id="A0" Name="Backbone"/>
          <Area Address="1" Id="A1" Puid="42" Comment="North">
            <Line Address="0" Id="Main" MediumTypeRefId="MT-5"/>
            <Line Address="1" Id="L" Name="Ground floor">
              <Segment Number="0" Id="S0" MediumTypeRefId="MT-0"/>
              <Segment Number="1" Id="S1" MediumTypeRefId="MT-2" DomainAddress="234">
                <DeviceInstance Id="D" Name="Living room" Address="0" ProductRefId="P"
                    Hardware2ProgramRefId="HP2" Puid="34" SerialNumber="AQID" InstallationHints="UV01"
                    IndividualAddressLoaded="1" ApplicationProgramLoaded="false">
                  <AdditionalAddresses><Address Address="15" Name="Tunnel"/><Address Name="Parked"/></AdditionalAddresses>
                  <GroupObjectTree><Nodes><Node Type="Folder"><Nodes>
                    <Node Type="Channel" RefId="CH1" Text="Light" Number="1"/>
                  </Nodes></Node></Nodes></GroupObjectTree>
                </DeviceInstance>
              </Segment>
            </Line>
          </Area>
          <UnassignedDevices><DeviceInstance Id="U" ProductRefId="P" Hardware2ProgramRefId="HP2"/></UnassignedDevices>
        </Topology></Installation></Installations></Project>
        """;

    [TestMethod]
    public async Task ImportedDevicesRemainUnreviewedWithOrWithoutProductMetadata()
    {
        var topology = Structure.Replace("ProductRefId=\"prod2\"", "ProductRefId=\"P\" Hardware2ProgramRefId=\"HP2\"");
        using var stream = Archive(null,
            ("P-0001/0.xml", Xml(topology)),
            ("M-0001/Hardware.xml", Xml(ProductData)),
            ("M-0001/M-0001_A-2.xml", Xml("<ApplicationProgram Id=\"A2\" Name=\"Dimmaktor\"/>")),
            ("P-0001/project.xml", Metadata("Haus")), ("knx_master.xml", Xml("")));
        var project = KnxProjectMapper.Map(new EtsProjectReader().Read(stream));
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var dimmer = await db.Devices.SingleAsync(d => d.OrderNumber == "123");
        Assert.AreEqual("Dimmaktor", (await db.KnxApplications.SingleAsync()).Name);
        var reserve = await db.Devices.SingleAsync(d => d.Name == "Reserve");
        foreach (var device in new[] { dimmer, reserve })
        {
            Assert.AreEqual(DeviceType.Unknown, device.Type);
            Assert.IsNull(device.TypeSource);
            Assert.IsNull(device.TypeConfidence);
            Assert.IsNull(device.TypeStatus);
        }

        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var building = (await repository.GetProjectItemTreeAsync(project.Id, true)).Single(b => b.Name == "Haus");
        var selection = new StructureSelection(new ObservableProjectItem(building));
        Assert.AreEqual(DeviceType.Unknown, selection.Devices.Single().Device.Type);

        repository.ChangeDeviceType(dimmer.Id, DeviceType.SwitchingActuator);
        db.ChangeTracker.Clear();
        var corrected = await db.Devices.SingleAsync(d => d.Id == dimmer.Id);
        Assert.AreEqual(DeviceTypeSource.Manual, corrected.TypeSource);
        Assert.IsNull(corrected.TypeConfidence);
    }

    private const string ProductData = """
        <ManufacturerData><Manufacturer RefId="M-0001">
          <Hardware><Hardware Id="H" Name="Relay" SerialNumber="HW01" VersionNumber="3" BusCurrent="1.0e+001" IsCoupler="0">
            <Products><Product Id="P" Text="Switch" OrderNumber="123" WidthInMillimeter="7.2e+001" IsRailMounted="1"/></Products>
            <Hardware2Programs>
              <Hardware2Program Id="HP1"><ApplicationProgramRef RefId="A1"/></Hardware2Program>
              <Hardware2Program Id="HP2" MediumTypes="MT-0 MT-2"><ApplicationProgramRef RefId="A2"/></Hardware2Program>
            </Hardware2Programs>
          </Hardware></Hardware>
          <Languages><Language Identifier="de-DE"><TranslationUnit RefId="H"><TranslationElement RefId="P">
            <Translation AttributeName="Text" Text="Schalter"/>
          </TranslationElement></TranslationUnit></Language></Languages>
        </Manufacturer></ManufacturerData>
        """;

    private static MemoryStream FullArchive(string manufacturer) => Archive(null,
        ("P-0001/0.xml", Xml(Site)),
        ("M-0001/Catalog.xml", Xml("<CatalogItem Id=\"CI\" ProductRefId=\"P\" Name=\"Switch\" Hardware2ProgramRefId=\"HP2\"/>")),
        ("M-0001/Hardware.xml", Xml(ProductData)),
        ("M-0001/M-0001_A-2.xml", Xml("<ApplicationProgram Id=\"A2\" Name=\"Switching\" ApplicationNumber=\"17\" ApplicationVersion=\"32\" MaskVersion=\"MV-1\"/>")),
        ("P-0001/project.xml", Xml("<Project Id=\"P-0001\"><ProjectInformation Name=\"Haus\" GroupAddressStyle=\"TwoLevel\"/></Project>")),
        ("knx_master.xml", Xml($"""
            <Manufacturer Id="M-0001" Name="{manufacturer}"/>
            <MediumType Id="MT-0" Name="TP"/><MediumType Id="MT-2" Name="RF"/><MediumType Id="MT-5" Name="IP"/>
            """)));

    [TestMethod]
    [DataRow("Siemens")]
    [DataRow("New Vendor")]
    public async Task CompleteTopologyAndProductRoundTrip(string manufacturer)
    {
        using var stream = FullArchive(manufacturer);
        var source = new EtsProjectReader().Read(stream);
        Assert.AreEqual(EtsWarningCode.IncompleteAddress, source.Warnings.Single().Code);
        var product = source.Products.Single();
        Assert.AreEqual("Schalter", product.Translations["de-DE"]);
        Assert.AreEqual("CI", product.CatalogItems.Single().Id);
        Assert.AreEqual("A2", source.Devices.Single(d => d.Id == "D").ApplicationIds.Single());

        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = KnxProjectMapper.Map(source, await db.Manufacturers.ToListAsync());
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var site = await db.KnxInstallations.SingleAsync();
        Assert.AreEqual(GroupAddressStyle.TwoLevel, site.AddressStyle);
        Assert.AreEqual((await db.KnxLines.SingleAsync(l => l.Number == 1)).Id.ToString(), site.DefaultLineRefId);
        Assert.AreEqual(2, site.Areas.Count);
        Assert.IsEmpty(site.Areas.Single(a => a.Number == 0).Lines);
        var area = site.Areas.Single(a => a.Number == 1);
        Assert.IsNull(area.Puid);
        Assert.AreEqual("IP", area.Lines.Single(l => l.Number == 0).Medium);
        Assert.AreEqual(2, await db.KnxSegments.CountAsync());
        var participant = site.Participants.Single(p => p.Number == 0);
        Assert.AreEqual("1.1.0", participant.Address.ToString());
        Assert.AreEqual("RF", participant.Segment.Medium);
        Assert.AreEqual("234", participant.Segment.DomainAddress);
        Assert.AreEqual("AQID", participant.SerialNumber);
        Assert.AreEqual(true, participant.IndividualAddressLoaded);
        Assert.AreEqual(false, participant.ApplicationProgramLoaded);
        Assert.IsNull(participant.ParametersLoaded);
        Assert.AreEqual($"{participant.ProductId}/1", participant.HardwareProgramRefId);
        Assert.AreEqual((await db.KnxApplications.SingleAsync()).Id.ToString(), participant.ApplicationRefIds.Single());
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var tree = await repository.GetProjectItemTreeAsync(project.Id, true);
        Assert.AreEqual("Switching", tree.OfType<Device>().Single(d => d.Id == participant.DeviceId).ApplicationName);
        Assert.AreEqual(32, (await db.KnxApplications.SingleAsync()).Version);
        Assert.AreEqual("Light", participant.Channels.Single().Name);
        Assert.AreEqual(15, participant.AdditionalAddresses.Single(a => a.Name == "Tunnel").Number);
        Assert.IsNull(participant.AdditionalAddresses.Single(a => a.Name == "Parked").Number);
        Assert.AreEqual(72d, participant.Product.WidthInMillimeter);
        Assert.AreEqual(10d, participant.Product.BusCurrent);
        Assert.AreEqual("HW01", participant.Product.HardwareSerialNumber);
        Assert.IsTrue(participant.Device.IsRailMounted);
        Assert.AreEqual(manufacturer, participant.Device.Manufacturer.Name);
        Assert.AreEqual(1, await db.Manufacturers.CountAsync(m => m.Name == manufacturer));
        var reserve = site.Participants.Single(p => p.Number == null);
        Assert.AreEqual("Switch", reserve.Device.Name);
        Assert.IsNull(reserve.Address);
        Assert.AreEqual(participant.ProductId, reserve.ProductId);
        Assert.AreEqual(participant.Device.ManufacturerId, reserve.Device.ManufacturerId);
    }

    [TestMethod]
    public async Task MultipleInstallationsHaveIndependentAddressSpaces()
    {
        using var stream = Archive(null, ("knx_master.xml", Xml("")), ("project.xml", Metadata("X")),
            ("1.xml", Xml(Site.Replace("InstallationId=\"0\"", "InstallationId=\"1\""))), ("0.xml", Xml(Site)));
        var source = new EtsProjectReader().Read(stream);
        Assert.HasCount(2, source.Installations);
        Assert.HasCount(4, source.Devices);
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        await InsertRevision(db, new(source, "multi"));
        db.ChangeTracker.Clear();
        Assert.AreEqual(2, await db.KnxParticipants.CountAsync(p => p.Number == 0));
        Assert.AreEqual(2, await db.KnxInstallations.CountAsync());
        var mappings = await db.EtsImportMappings.Where(m => m.EntityType == "Participant" && m.ExternalId == "D").ToListAsync();
        Assert.AreEqual(2, mappings.Select(m => m.ParentId).Distinct().Count());
    }

    [TestMethod]
    public void RejectsAddressCollisionAcrossSegments()
    {
        var conflict = Site.Replace("MediumTypeRefId=\"MT-0\"/>",
            "MediumTypeRefId=\"MT-0\"><DeviceInstance Id=\"Conflict\" Address=\"15\"/></Segment>");
        using var archive = Archive(null, ("knx_master.xml", Xml("")), ("project.xml", Metadata("X")), ("0.xml", Xml(conflict)));
        Assert.AreEqual(EtsError.DuplicateAddress,
            Assert.ThrowsExactly<EtsImportException>(() => new EtsProjectReader().Read(archive)).Error);
    }

    [TestMethod]
    public async Task UpgradeRetainsExistingParticipantsAndObjectLinks()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261221214605_KnxDatapointCatalog");
        var project = Guid.NewGuid();
        var device = Guid.NewGuid();
        var site = Guid.NewGuid();
        var participant = Guid.NewGuid();
        var obj = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Projects (Id,Name,Number,State) VALUES ({project},'Home','1',0)");
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id,ProjectId,Name) VALUES ({device},{project},'A')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Devices (Id,Type,BusType,IsRailMounted,DivisionUnits) VALUES ({device},2,1,1,4)");
        await db.Database.ExecuteSqlAsync($"INSERT INTO KnxInstallations (Id,ProjectId,Name,AddressStyle) VALUES ({site},{project},'KNX',0)");
        await db.Database.ExecuteSqlAsync($"INSERT INTO KnxParticipants (Id,ProjectId,InstallationId,DeviceId,AddressIssue,ApplicationRefId) VALUES ({participant},{project},{site},{device},1,'old')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO KnxComObjects (Id,InstallationId,ParticipantId,Number) VALUES ({obj},{site},{participant},7)");
        await db.Database.MigrateAsync();
        Assert.AreEqual(participant, (await db.KnxComObjects.SingleAsync()).ParticipantId);
        var migrated = await db.KnxParticipants.SingleAsync();
        Assert.AreEqual("old", migrated.ApplicationRefId);
        Assert.AreEqual("old", migrated.ApplicationRefIds.Single());
        var existing = await db.Devices.SingleAsync();
        Assert.AreEqual(DeviceType.DimmingActuator, existing.Type);
        Assert.IsNull(existing.TypeSource);
        Assert.IsNull(existing.TypeConfidence);
        Assert.IsNull(existing.TypeStatus);
    }
}
