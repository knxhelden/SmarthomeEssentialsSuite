using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using Microsoft.Extensions.Logging.Abstractions;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class KnxTests
{
    private const string Previous = "20261221161142_AddCabinetOrderNumber";

    [TestMethod]
    public void AllAddressValuesRoundTrip()
    {
        foreach (var style in Enum.GetValues<GroupAddressStyle>())
        {
            for (int i = 1; i <= ushort.MaxValue; i++)
            {
                var value = new KnxGroupAddressValue(i);
                Assert.IsTrue(KnxGroupAddressValue.TryParse(value.Format(style), out var parsed));
                Assert.AreEqual(value, parsed);
            }
        }
        for (int i = 0; i <= ushort.MaxValue; i++)
        {
            var value = new KnxIndividualAddress((ushort)i);
            Assert.IsTrue(KnxIndividualAddress.TryParse(value.ToString(), out var parsed));
            Assert.AreEqual(value, parsed);
        }
        var example = new KnxGroupAddressValue(2305);
        Assert.AreEqual("1/1/1", example.ToString());
        Assert.AreEqual("1/257", example.Format(GroupAddressStyle.TwoLevel));
        foreach (var s in new[] { "0", "0/0/0", "1/8/0", "32/1", "1/2048", "1/0/256", "-1", "1//3", "65536" })
            Assert.IsFalse(KnxGroupAddressValue.TryParse(s, out _));
        foreach (var s in new[] { "16.0.1", "1.16.0", "1.1.256", "0.1", "1.-1.4" })
            Assert.IsFalse(KnxIndividualAddress.TryParse(s, out _));
    }

    [TestMethod]
    public void DatapointTypesKeepMainAndSubtypeDistinct()
    {
        Assert.IsTrue(KnxDptId.TryParse("DPT-1", out var main));
        Assert.IsNull(main.Sub);
        Assert.IsTrue(KnxDptId.TryParse("DPST-1-1", out var subtype));
        Assert.AreEqual("1.001", subtype.ToString());
        Assert.IsTrue(KnxDptId.TryParse("1.001", out var parsed));
        Assert.AreEqual(subtype, parsed);
        Assert.AreNotEqual(main, new KnxDptId(1, 0));
        foreach (var s in new[] { "1.", "DPST-1", "DPT-0", "1.65536", "1.1.1", "DPT-1.1" })
            Assert.IsFalse(KnxDptId.TryParse(s, out _));
    }

    private static async Task<Guid> OldBuilding(ShesDbContext db, Guid project)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Projects (Id,Name,Number,State) VALUES ({project},'Haus','1',0)");
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id,Name) VALUES ({id},'Haus')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Buildings (Id,ProjectId) VALUES ({id},{project})");
        return id;
    }

    private static async Task<Guid> OldDevice(ShesDbContext db, Guid parent, int? number, int bus = 1)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id,Name,ParentId) VALUES ({id},'A12',{parent})");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Devices (Id,Type,BusType,KnxTopologyArea,KnxTopologyLine,KnxTopologyAddress,IsRailMounted,DivisionUnits,OrderNumber)
            VALUES ({id},0,{bus},1,2,{number},1,8,'ABC')
            """);
        return id;
    }

    [TestMethod]
    public async Task LegacyBusTypesMigrateAndAllOptionsRoundTrip()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.GetService<IMigrator>().MigrateAsync(Previous);
        var building = await OldBuilding(db, Guid.NewGuid());
        BusType[] expected = [BusType.Unknown, BusType.Knx, BusType.Mqtt, BusType.Ip, BusType.Ip,
            BusType.HomematicIp, BusType.OneWire, BusType.ZWave, BusType.Dali, BusType.Ip];
        var ids = new Guid[expected.Length];
        for (int i = 0; i < ids.Length; i++)
            ids[i] = await OldDevice(db, building, null, i);

        await db.Database.MigrateAsync();
        for (int i = 0; i < ids.Length; i++)
            Assert.AreEqual(expected[i], await db.Devices.Where(d => d.Id == ids[i]).Select(d => d.BusType).SingleAsync());

        var repo = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        foreach (var type in Enum.GetValues<BusType>())
        {
            repo.ChangeBusType(ids[0], type);
            Assert.AreEqual(type, await db.Devices.Where(d => d.Id == ids[0]).Select(d => d.BusType).SingleAsync());
        }
    }

    [TestMethod]
    public async Task LegacyMigrationSeparatesProjectsAndPreservesAddressConflicts()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.GetService<IMigrator>().MigrateAsync(Previous);
        var project = Guid.NewGuid();
        var building = await OldBuilding(db, project);
        var room = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id,Name,ParentId) VALUES ({room},'Raum',{building})");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Rooms (Id) VALUES ({room})");
        var device = await OldDevice(db, room, 23);
        await OldDevice(db, room, 24);
        await OldDevice(db, room, 24);
        await OldDevice(db, room, null);
        await OldDevice(db, room, 256);
        await OldDevice(db, room, 23, 2);
        await OldDevice(db, await OldBuilding(db, Guid.NewGuid()), 23);

        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        Assert.AreEqual(2, await db.KnxInstallations.CountAsync());
        Assert.AreEqual(2, await db.KnxLines.CountAsync());
        Assert.AreEqual(7, await db.Devices.CountAsync());
        var participants = await db.KnxParticipants.ToListAsync();
        Assert.HasCount(6, participants);
        Assert.AreEqual(2, participants.Count(p => p.Number == 23));
        var migrated = participants.Single(p => p.DeviceId == device);
        Assert.AreEqual("1.2.23", migrated.Address.ToString());
        Assert.AreEqual(project, migrated.Device.ProjectId);
        Assert.AreEqual(room, migrated.Device.ParentId);
        Assert.AreEqual("ABC", migrated.Device.OrderNumber);
        Assert.AreEqual(8f, migrated.Device.DivisionUnits);
        var duplicates = participants.Where(p => p.AddressIssue == KnxAddressIssue.Duplicate).ToList();
        Assert.HasCount(2, duplicates);
        Assert.IsTrue(duplicates.All(p => p.Number == null && p.Device.KnxTopologyAddress == 24));
        Assert.AreEqual(1, participants.Count(p => p.AddressIssue == KnxAddressIssue.Invalid));
        Assert.AreEqual(1, participants.Count(p => p.AddressIssue == KnxAddressIssue.Incomplete));
        Assert.AreEqual(1, await db.Database.SqlQueryRaw<int>("SELECT foreign_keys AS Value FROM pragma_foreign_keys").SingleAsync());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task BrokenTreeStopsBeforeChangingOldData(bool cycle)
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.GetService<IMigrator>().MigrateAsync(Previous);
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO ProjectItems (Id,Name) VALUES ({id},'Unbekannt')");
        if (cycle) await db.Database.ExecuteSqlAsync($"UPDATE ProjectItems SET ParentId={id} WHERE Id={id}");
        var error = await Assert.ThrowsExactlyAsync<SqliteException>(() => db.Database.MigrateAsync());
        StringAssert.Contains(error.Message, "Projektbaum");
        Assert.AreEqual(1, await db.Database.SqlQueryRaw<int>("SELECT foreign_keys AS Value FROM pragma_foreign_keys").SingleAsync());
        Assert.AreEqual(Previous, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.AreEqual(1, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM ProjectItems").SingleAsync());
    }

    [TestMethod]
    public async Task ForeignKeysRejectCrossProjectAndCrossInstallationAssignments()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "Haus", Number = "01" };
        var other = new Project { Name = "Villa", Number = "02" };
        var a = new KnxInstallation { Name = "A", ProjectId = project.Id };
        var b = new KnxInstallation { Name = "B", ProjectId = project.Id };
        project.KnxInstallations.Add(a);
        project.KnxInstallations.Add(b);
        var device = new Device { Name = "A12", ProjectId = project.Id };
        var foreign = new Device { Name = "A12", ProjectId = other.Id };
        other.Items.Add(foreign);
        project.Items.Add(device);
        var obj = new KnxComObject { Number = 1 };
        a.AddParticipant(device, 1, 1, 1).Objects.Add(obj);
        var address = new KnxGroupAddress { Address = new(1) };
        b.GroupAddresses.Add(address);
        db.Projects.AddRange(project, other);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        db.KnxParticipants.Add(new KnxParticipant
        {
            ProjectId = project.Id, DeviceId = foreign.Id, InstallationId = a.Id
        });
        await Assert.ThrowsExactlyAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.KnxAssociations.Add(new KnxAssociation
        {
            InstallationId = a.Id, ComObjectId = obj.Id, GroupAddressId = address.Id
        });
        await Assert.ThrowsExactlyAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        await Assert.ThrowsExactlyAsync<SqliteException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE ProjectItems SET ParentId={foreign.Id} WHERE Id={device.Id}"));

        // A complete project may still be removed without touching another project.
        await db.Database.ExecuteSqlAsync($"DELETE FROM Projects WHERE Id={project.Id}");
        Assert.AreEqual(foreign.Id, (await db.Devices.SingleAsync()).Id);
        Assert.IsEmpty(await db.KnxParticipants.ToListAsync());
    }

    [TestMethod]
    public async Task TreesRejectCyclesAndPreserveChildren()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "Haus", Number = "01" };
        var building = new Building { Name = "Haus" };
        var room = new Room { Name = "Zimmer" };
        project.Items.Add(building);
        building.Children.Add(room);
        var installation = new KnxInstallation { Name = "KNX" };
        var range = new KnxGroupRange { Name = "Licht" };
        var child = new KnxGroupRange { Name = "Status" };
        project.KnxInstallations.Add(installation);
        installation.GroupRanges.Add(range);
        range.Children.Add(child);
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Assert.ThrowsExactlyAsync<SqliteException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE ProjectItems SET ParentId={room.Id} WHERE Id={building.Id}"));
        await Assert.ThrowsExactlyAsync<SqliteException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE KnxGroupRanges SET ParentId={child.Id} WHERE Id={range.Id}"));
        await Assert.ThrowsExactlyAsync<SqliteException>(() =>
            db.Database.ExecuteSqlAsync($"DELETE FROM ProjectItems WHERE Id={building.Id}"));
        Assert.AreEqual(building.Id, (await db.Rooms.SingleAsync()).ParentId);
    }

    [TestMethod]
    public async Task ObjectLinksAndDptCandidatesRoundTrip()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = new Project { Name = "Haus", Number = "01" };
        var knx = new KnxInstallation { Name = "KNX", ProjectId = project.Id };
        project.KnxInstallations.Add(knx);
        var device = new Device { Name = "A12", ProjectId = project.Id, BusType = BusType.Knx };
        project.Items.Add(device);
        var participant = knx.AddParticipant(device, 1, 1, 23);
        var channel = new KnxChannel { Name = "A" };
        participant.Channels.Add(channel);
        var obj = new KnxComObject { Number = 10, Channel = channel, Write = true };
        participant.Objects.Add(obj);
        var address = new KnxGroupAddress { Address = new(2305) };
        knx.GroupAddresses.Add(address);
        obj.DatapointTypes.Add(new KnxDpt { Code = new(1) });
        var switchType = await db.KnxDpts.AsTracking().SingleAsync(d => d.Main == 1 && d.Sub == 1);
        address.DatapointTypes.Add(switchType);
        obj.Associations.Add(new KnxAssociation { GroupAddress = address, IsSending = true });
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var link = await db.KnxAssociations.SingleAsync();
        Assert.AreEqual("1.001", link.GroupAddress.DatapointTypes.Single().Code.ToString());
        Assert.IsNull(link.ComObject.DatapointTypes.Single().Sub);
        Assert.IsNull(link.ComObject.Read);
        Assert.AreEqual("A", link.ComObject.Channel.Name);
        Assert.AreEqual("1/1/1", link.GroupAddress.Address.ToString());
        var second = new KnxGroupAddress { Address = new(2306), InstallationId = knx.Id };
        db.KnxGroupAddresses.Add(second);
        db.KnxAssociations.Add(new KnxAssociation
        {
            InstallationId = knx.Id, ComObjectId = obj.Id, GroupAddress = second, IsSending = true
        });
        await Assert.ThrowsExactlyAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
