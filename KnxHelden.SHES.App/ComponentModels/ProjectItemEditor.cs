using CommunityToolkit.Mvvm.ComponentModel;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using System;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed partial class ProjectItemEditor(
    ObservableProjectItem item,
    Func<ObservableProjectItem, string, string, Task<bool>> save) : ObservableObject
{
    public ObservableProjectItem Item { get; } = item;

    public bool ShowPhysicalAddress => Item.entity is Device;
    public string PhysicalAddress => Item.entity is Device device
        ? new ObservableDevice(device).PhysicalAddress : string.Empty;

    [ObservableProperty]
    public partial string Name { get; set; } = item.Name ?? string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = item.Description ?? string.Empty;

    [ObservableProperty]
    public partial bool InvalidName { get; private set; }

    [ObservableProperty]
    public partial bool SaveFailed { get; private set; }

    public bool HasChanges => Name != (Item.Name ?? string.Empty) ||
                              Description != (Item.Description ?? string.Empty);

    private Task _pending = Task.CompletedTask;
    private (string Name, string Description)? _lastRequest;

    partial void OnNameChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) InvalidName = false;
    }

    public Task CommitAsync()
    {
        InvalidName = string.IsNullOrWhiteSpace(Name);
        if (InvalidName)
        {
            SaveFailed = false;
            return _pending;
        }

        // Enter, focus loss and selection changes may commit the same edit.
        if (!_pending.IsCompleted && _lastRequest == (Name, Description)) return _pending;
        _lastRequest = (Name, Description);
        return _pending = WriteAsync(_pending, Name, Description);
    }

    private async Task WriteAsync(Task previous, string name, string description)
    {
        await previous;
        SaveFailed = false;
        if (name == (Item.Name ?? string.Empty) && description == (Item.Description ?? string.Empty)) return;

        try
        {
            if (await save(Item, name, description))
            {
                Item.Name = name;
                Item.Description = description;
                return;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }

        SaveFailed = !InvalidName;
    }
}
