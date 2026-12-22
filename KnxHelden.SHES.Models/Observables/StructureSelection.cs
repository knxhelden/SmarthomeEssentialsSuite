using KnxHelden.SHES.Models.Entities;
using System.Collections.Generic;

#nullable enable

namespace KnxHelden.SHES.Models.Observables;

public sealed record StructureDevice(ObservableProjectItem Location, ObservableDevice Device);

public sealed class StructureSelection
{
    public IReadOnlyList<StructureDevice> Devices { get; }
    public bool ShowCabinet { get; }

    public StructureSelection(ObservableProjectItem? item)
    {
        ShowCabinet = item?.entity is Cabinet;
        var devices = new List<StructureDevice>();
        if (item != null)
            CollectDevices(item, devices);
        Devices = devices;
    }

    private static void CollectDevices(ObservableProjectItem parent, List<StructureDevice> devices)
    {
        foreach (var child in parent.Children)
        {
            if (child.entity is Device device)
                devices.Add(new StructureDevice(parent, new ObservableDevice(device)));

            CollectDevices(child, devices);
        }
    }
}
