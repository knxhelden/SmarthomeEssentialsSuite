using KnxHelden.SHES.Models.Entities;
using System.Collections.Generic;
using System.Collections.ObjectModel;

#nullable enable

namespace KnxHelden.SHES.Models.Observables;

public sealed record StructureDevice(ObservableProjectItem Location, ObservableProjectItem Item)
{
    public ObservableDevice Device => Item.DeviceDetails;
}

public interface IStructureNode
{
    string Name { get; }
    string Icon { get; }
    bool IsInactive { get; }
    ObservableCollection<IStructureNode>? TreeChildren { get; }
}

public sealed record StructureFunction(string Name, string? TypeName, System.Guid Id,
    Entities.Knx.StandardFunctionType StandardType, System.Guid InstallationId, string? Description = null) : IStructureNode
{
    public string Icon => "\U000F0295"; // mdi-function
    public bool IsInactive => false;
    public ObservableCollection<IStructureNode>? TreeChildren => null;
}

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
        if (IsContainer && getFunctions != null)
            item!.SetFunctions(Functions);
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
            if (child.entity is Device)
                devices.Add(new StructureDevice(parent, child));

            CollectDevices(child, devices);
        }
    }
}
