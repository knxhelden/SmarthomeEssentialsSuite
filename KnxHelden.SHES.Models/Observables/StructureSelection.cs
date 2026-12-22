using KnxHelden.SHES.Models.Entities;
using System.Collections.Generic;

#nullable enable

namespace KnxHelden.SHES.Models.Observables;

public sealed record StructureDevice(ObservableProjectItem Location, ObservableDevice Device);

public sealed record StructureFunction(string Name, string? TypeName, System.Guid Id,
    Entities.Knx.StandardFunctionType StandardType, System.Guid InstallationId);

public sealed class StructureSelection
{
    public ObservableProjectItem? Location { get; }
    public IReadOnlyList<StructureDevice> Devices { get; }
    public bool ShowCabinet { get; }

    public bool IsContainer { get; }
    public IReadOnlyList<StructureFunction> Functions { get; }
    public bool ShowEmptyFunctions => IsContainer && Functions.Count == 0;

    public StructureSelection(ObservableProjectItem? item,
        System.Func<System.Guid, IReadOnlyList<StructureFunction>>? getFunctions = null)
    {
        Location = item;
        IsContainer = item?.entity is not (null or Device);
        Functions = IsContainer && getFunctions != null ? getFunctions(item!.entity.Id) : [];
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
