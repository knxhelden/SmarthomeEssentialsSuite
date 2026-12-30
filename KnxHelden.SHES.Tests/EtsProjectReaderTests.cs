using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.Zip;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed partial class EtsProjectReaderTests
{
    private const string Structure = """
        <Project Id="P-0001"><Installations><Installation>
          <Locations><Space Id="B" Type="Building" Name="Haus">
            <Space Id="X" Type="Extension"><Space Type="Room" Name="Küche">
              <DeviceInstanceRef RefId="dev1"/><DeviceInstanceRef RefId="missing"/>
            </Space></Space>
            <Space Type="DistributionBoard" Name="UV"><DeviceInstanceRef RefId="dev1"/></Space>
          </Space></Locations>
          <Topology><Area Address="2"><Line Address="3"><Segment>
            <DeviceInstance Id="dev1" ProductRefId="prod2" Address="4" Comment="Test"/>
            <DeviceInstance Id="dev2" Name="Reserve" ProductRefId="unknown"/>
          </Segment></Line></Area></Topology>
        </Installation></Installations></Project>
        """;

    private const string Hardware = """
        <ManufacturerData><Manufacturer><Hardware><Hardware Name="Aktor">
        <Products><Product Id="prod1" OrderNumber="123"/><Product Id="prod2" OrderNumber="456"/></Products>
        </Hardware></Hardware></Manufacturer></ManufacturerData>
        """;

    private static byte[] Xml(string content, int version = 21) =>
        Encoding.UTF8.GetBytes($"<KNX xmlns=\"http://knx.org/xml/project/{version}\">{content}</KNX>");

    private static byte[] Metadata(string name, int version = 21) =>
        Xml($"<Project Id=\"P-0001\"><ProjectInformation Name=\"{name}\"/></Project>", version);

    private static MemoryStream Archive(string? password, params (string Name, byte[] Content)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipOutputStream(stream) { IsStreamOwner = false, Password = password })
        {
            foreach (var (name, bytes) in entries)
            {
                var entry = new ZipEntry(name);
                if (password != null) entry.AESKeySize = 256;
                zip.PutNextEntry(entry);
                zip.Write(bytes);
                zip.CloseEntry();
            }
        }
        stream.Position = 0;
        return stream;
    }

    private static MemoryStream Fixture(string name = "Haus") => Archive(null,
        ("P-0001/0.xml", Xml(Structure)), ("M-0001/Hardware.xml", Xml(Hardware)),
        ("P-0001/project.xml", Metadata(name)), ("knx_master.xml", Xml("")));

    [TestMethod]
    [DataRow("", "")]
    [DataRow("ProjectNumber='  '", "")]
    [DataRow("ProjectNumber=' 0012-BV '", "0012-BV")]
    public void ImportsOptionalProjectNumber(string attribute, string expected)
    {
        using var stream = Archive(null, ("P-0001/0.xml", Xml(Structure)),
            ("M-0001/Hardware.xml", Xml(Hardware)),
            ("P-0001/project.xml", Xml($"<Project Id='P-0001'><ProjectInformation Name='Haus' {attribute}/></Project>")),
            ("knx_master.xml", Xml("")));
        var project = KnxProjectMapper.Map(new EtsProjectReader().Read(stream));
        Assert.AreEqual(expected, project.Number);
    }

    [TestMethod]
    public async Task MapsAndPersistsOneParticipantPerDevice()
    {
        using var stream = Fixture();
        var source = new EtsProjectReader().Read(stream);
        var project = KnxProjectMapper.Map(source);
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var repository = new ProjectRepository(NullLogger<ProjectRepository>.Instance, db);
        await repository.CreateAsync(project);

        Assert.IsTrue(await repository.ExistsAsync("Haus"));
        Assert.AreEqual(2, await db.Devices.CountAsync());
        Assert.AreEqual(2, await db.KnxParticipants.CountAsync());
        var participant = await db.KnxParticipants.SingleAsync(p => p.Number == 4);
        Assert.AreEqual("2.3.4", participant.Address.ToString());
        Assert.AreEqual("Küche", participant.Device.Parent.Name);
        Assert.AreEqual("456", participant.Device.OrderNumber);
        Assert.IsNull((await db.Devices.SingleAsync(d => d.Name == "Reserve")).ParentId);
        Assert.AreEqual(1, await db.Cabinets.CountAsync());
    }

    [TestMethod]
    public void ResolvesProductsAndLocationsIndependentlyOfEntryOrder()
    {
        using var stream = Fixture();
        var project = new EtsProjectReader().Read(stream);
        Assert.IsTrue(stream.CanRead);
        Assert.AreEqual("Haus", project.Name);
        Assert.AreEqual(21, project.SchemaVersion);
        Assert.HasCount(2, project.Devices);
        var device = project.Devices.Single(d => d.Id == "dev1");
        Assert.AreEqual("456", device.OrderNumber);
        Assert.AreEqual("Aktor", device.Name);
        Assert.AreEqual((2, 3, 4), (device.Area!.Value, device.Line!.Value, device.Number!.Value));
        var spaces = project.Spaces.Single().Children;
        Assert.AreEqual("Küche", spaces[0].Children.Single().Name);
        Assert.AreEqual("dev1", spaces[0].Children.Single().DeviceIds.Single());
        Assert.AreEqual(SpaceKind.Cabinet, spaces[1].Kind);
        Assert.IsEmpty(spaces[1].DeviceIds);
        CollectionAssert.AreEquivalent(new[] { EtsWarningCode.UnknownSpace, EtsWarningCode.MissingDevice,
            EtsWarningCode.MultipleLocations, EtsWarningCode.IncompleteAddress, EtsWarningCode.MissingProduct },
            project.Warnings.Select(w => w.Code).ToArray());
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void OptionsAreIndependent(bool spaces, bool devices)
    {
        using var stream = Fixture();
        var project = new EtsProjectReader().Read(stream, new(spaces, devices));
        Assert.AreEqual(spaces ? 1 : 0, project.Spaces.Count);
        Assert.AreEqual(devices ? 2 : 0, project.Devices.Count);
        Assert.AreEqual(devices ? 2 : 0, project.Products.Count);
        if (spaces && !devices)
        {
            var mapped = KnxProjectMapper.Map(project);
            Assert.IsNotEmpty(mapped.Items);
            Assert.IsEmpty(mapped.KnxInstallations.SelectMany(i => i.Participants));
        }
        if (!devices) Assert.IsFalse(project.Warnings.Any(w => w.Code == EtsWarningCode.MissingDevice));
    }

    [TestMethod]
    [DataRow(20)]
    [DataRow(21)]
    public async Task ReadsEncryptedProjectAndRejectsWrongPassword(int version)
    {
        const string password = "Test-Ä";
        var key = version == 20 ? password : Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(
            Encoding.Unicode.GetBytes(password), "21.project.ets.knx.org"u8, 65536, HashAlgorithmName.SHA256, 32));
        using var inner = Archive(key, ("0.xml", Xml(Structure, version)), ("project.xml", Metadata("UV", version)));
        using var outer = Archive(null, ("knx_master.xml", Xml("", version)), ("P-0001.zip", inner.ToArray()));
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, outer.ToArray());
            var reader = new EtsProjectReader();
            Assert.IsTrue(await reader.IsProtectedAsync(path));
            var missing = await Assert.ThrowsExactlyAsync<EtsImportException>(() => reader.ReadAsync(path));
            Assert.AreEqual(EtsError.PasswordRequired, missing.Error);
            var wrong = await Assert.ThrowsExactlyAsync<EtsImportException>(() => reader.ReadAsync(path, password: "wrong"));
            Assert.AreEqual(EtsError.ProtectedArchive, wrong.Error);
            var project = await reader.ReadAsync(path, password: password);
            Assert.AreEqual("UV", project.Name);
            Assert.AreEqual(version, project.SchemaVersion);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task ConcurrentReadsDoNotShareProjectState()
    {
        var reader = new EtsProjectReader();
        var projects = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => Task.Run(() =>
        {
            using var stream = Fixture(i.ToString());
            return reader.Read(stream);
        })));
        for (var i = 0; i < projects.Length; i++)
        {
            Assert.AreEqual((i + 1).ToString(), projects[i].Name);
            Assert.HasCount(2, projects[i].Products);
        }
    }

    [TestMethod]
    public void RejectsInvalidInputBeforeReturningAnyData()
    {
        var reader = new EtsProjectReader();
        void Reject(MemoryStream stream, EtsError error)
        {
            using (stream)
            {
                var ex = Assert.ThrowsExactly<EtsImportException>(() => reader.Read(stream));
                Assert.AreEqual(error, ex.Error);
            }
        }
        Reject(new MemoryStream([1, 2, 3]), EtsError.InvalidArchive);
        Reject(Archive(null, ("project.xml", Metadata("X"))), EtsError.InvalidProject);
        Reject(Archive(null, ("knx_master.xml", Xml("")), ("project.xml", Metadata("X"))), EtsError.InvalidProject);
        Reject(Archive(null, ("knx_master.xml", Xml("")), ("0.xml", Xml("<broken>"))), EtsError.InvalidXml);
        Reject(Archive(null, ("knx_master.xml", Xml("")), ("project.xml", Metadata("X")),
            ("0.xml", Xml(Structure.Replace("Name=\"Reserve\"", "Address=\"4\"")))), EtsError.DuplicateAddress);
        Reject(Archive(null, ("knx_master.xml", Xml("")), ("P-0001/project.xml", Metadata("A")),
            ("P-0002/0.xml", Xml(Structure))), EtsError.MultipleProjects);
        Reject(Archive(null, ("knx_master.xml", Xml("")), ("project.xml", Metadata("X")),
            ("0.xml", Xml(Structure)), ("1.xml", Xml(Structure))), EtsError.MultipleProjects);
        Reject(Archive(null, ("knx_master.xml", Xml("")), ("project.xml", Metadata("X", 20))),
            EtsError.UnsupportedSchema);
        Reject(Archive(null, ("knx_master.xml", Encoding.UTF8.GetBytes("<!DOCTYPE KNX><KNX/>"))), EtsError.InvalidXml);
        using var cancelled = Fixture();
        Assert.ThrowsExactly<OperationCanceledException>(() => reader.Read(cancelled, cancellation: new CancellationToken(true)));
    }
}
