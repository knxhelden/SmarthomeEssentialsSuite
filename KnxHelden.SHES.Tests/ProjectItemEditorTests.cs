using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Extensions;
using KnxHelden.SHES.Models.Observables;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Tests;

[TestClass]
public class ProjectItemEditorTests
{
    private static ProjectItemEditor ReadInfo(ProjectItem item) =>
        new(new ObservableProjectItem(item), (_, _, _) => throw new InvalidOperationException());

    [TestMethod]
    public void CabinetOffersDeviceAsChild()
    {
        var options = new Cabinet().GetRestrictChildrenInfos();
        Assert.IsTrue(options.Exists(option => option.FullName == typeof(Device).FullName));
    }

    [TestMethod]
    public void ContainerCountsDevicesAcrossRooms()
    {
        Assert.AreEqual(0, ReadInfo(new Room()).DeviceCount);
        Room FilledRoom() => new() { Children = { new Device(), new Device(), new Device() } };
        var floor = ReadInfo(new Floor { Children = { FilledRoom(), FilledRoom() } });
        Assert.IsTrue(floor.IsContainer);
        Assert.AreEqual(6, floor.DeviceCount);
    }

    [TestMethod]
    public void DeviceInfoUsesItsOwnProduct()
    {
        var editor = ReadInfo(new Device
        {
            ApplicationName = "Switching",
            KnxParticipants =
            {
                new KnxParticipant
                {
                    Product = new KnxProductInfo
                    {
                        ManufacturerName = "MDT", OrderNumber = "BE-GT2Tx.01", BusCurrent = 10
                    }
                }
            }
        });
        Assert.IsFalse(editor.IsContainer);
        Assert.AreEqual("MDT", editor.Manufacturer);
        Assert.AreEqual("BE-GT2Tx.01", editor.OrderNumber);
        Assert.AreEqual("Switching", editor.ApplicationName);
        Assert.AreEqual("10 mA", editor.BusCurrent);
        var empty = ReadInfo(new Device());
        Assert.AreEqual("–", empty.Manufacturer);
        Assert.AreEqual("–", empty.OrderNumber);
        Assert.AreEqual("–", empty.ApplicationName);
        Assert.AreEqual("–", empty.BusCurrent);
    }

    [TestMethod]
    public async Task PhysicalAddressIsDeviceSpecificAndDoesNotCreateChanges()
    {
        int saves = 0;
        ProjectItemEditor Open(ProjectItem item) =>
            new(new ObservableProjectItem(item), (_, _, _) =>
            {
                saves++;
                return Task.FromResult(true);
            });

        var device = new Device { Name = "Sensor" };
        var editor = Open(device);
        Assert.IsTrue(editor.ShowPhysicalAddress);
        Assert.AreEqual(string.Empty, editor.PhysicalAddress);

        var line = new KnxLine { Area = new KnxArea { Number = 1 }, Number = 2 };
        device.KnxParticipants.Add(new KnxParticipant { Line = line, Number = 3 });
        device.KnxParticipants.Add(new KnxParticipant { Line = line, Number = 4 });
        Assert.AreEqual("1.2.3, 1.2.4", editor.PhysicalAddress);
        Assert.IsFalse(editor.HasChanges);
        await editor.CommitAsync();
        Assert.AreEqual(0, saves);
        Assert.IsFalse(Open(new Cabinet()).ShowPhysicalAddress);
    }

    [TestMethod]
    public async Task InvalidNameAndFailureKeepDraftForRetry()
    {
        var item = new ObservableProjectItem { Name = "Alt" };
        int attempts = 0;
        var editor = new ProjectItemEditor(item, (_, _, _) =>
            ++attempts == 1 ? throw new InvalidOperationException() : Task.FromResult(true));

        editor.Name = " ";
        editor.Description = "Entwurf";
        await editor.CommitAsync();
        Assert.IsTrue(editor.InvalidName);
        Assert.AreEqual(0, attempts);

        editor.Name = "Neu";
        await editor.CommitAsync();
        Assert.IsTrue(editor.SaveFailed);
        Assert.AreEqual("Alt", item.Name);
        Assert.AreEqual("Neu", editor.Name);

        await editor.CommitAsync();
        Assert.IsFalse(editor.SaveFailed);
        Assert.AreEqual("Neu", item.Name);
        Assert.AreEqual("Entwurf", item.Description);
    }

    [TestMethod]
    public async Task RevertingDuringSaveWritesInOrderAndSkipsDuplicateCommits()
    {
        var item = new ObservableProjectItem { Name = "A" };
        var first = new TaskCompletionSource<bool>();
        int writes = 0;
        var editor = new ProjectItemEditor(item, (_, _, _) =>
            ++writes == 1 ? first.Task : Task.FromResult(true));
        await editor.CommitAsync();
        Assert.AreEqual(0, writes);
        editor.Name = "B";
        var pending = editor.CommitAsync();
        Assert.AreSame(pending, editor.CommitAsync());
        editor.Name = "A";
        var undo = editor.CommitAsync();
        Assert.AreEqual(1, writes);
        first.SetResult(true);
        await undo;
        Assert.AreEqual(2, writes);
        Assert.AreEqual("A", item.Name);
    }
}
