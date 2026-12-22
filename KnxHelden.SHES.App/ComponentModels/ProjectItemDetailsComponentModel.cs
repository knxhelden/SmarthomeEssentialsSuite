using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Models.Entities;
using Microsoft.Windows.ApplicationModel.Resources;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.ProjectItems;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed partial class ProjectItemDetailsComponentModel : ObservableRecipient
{
    private readonly IProjectItemService _service;
    private readonly ResourceLoader _resources;
    private readonly Dictionary<ObservableProjectItem, ProjectItemEditor> _drafts = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(ContainerType), nameof(RailMounted))]
    public partial ProjectItemEditor? Editor { get; private set; }

    public bool HasSelection => Editor != null;

    public string ContainerType => Editor?.Item.entity switch
    {
        Building => _resources.GetString("ItemInfo_Building"),
        BuildingPart => _resources.GetString("ItemInfo_BuildingPart"),
        Floor => _resources.GetString("ItemInfo_Floor"),
        Room => _resources.GetString("ItemInfo_Room"),
        Cabinet => _resources.GetString("ItemInfo_Cabinet"),
        Corridor => _resources.GetString("ItemInfo_Corridor"),
        Stair => _resources.GetString("ItemInfo_Stair"),
        _ => _resources.GetString("ItemInfo_Container")
    };

    public string RailMounted => Editor?.Item.entity is Device device
        ? _resources.GetString(device.IsRailMounted ? "ItemInfo_Yes" : "ItemInfo_No")
        : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedItems))]
    public partial string UnsavedItems { get; private set; } = string.Empty;

    public bool HasUnsavedItems => UnsavedItems.Length > 0;

    private void UpdateNotice() =>
        UnsavedItems = string.Join(", ", _drafts.Values
            .Where(d => d != Editor && (d.InvalidName || d.SaveFailed))
            .Select(d => d.Item.Name));

    public ProjectItemDetailsComponentModel(IProjectItemService service, ResourceLoader resources)
    {
        _resources = resources;
        _service = service;
        WeakReferenceMessenger.Default.Register<ProjectItemDetailsComponentModel, CurrentProjectItemSenderMessage>(
            this, static (recipient, message) => recipient.Select(message.Value));
    }

    private void Select(ObservableProjectItem? item)
    {
        if (ReferenceEquals(Editor?.Item, item)) return;
        // A tree selection can arrive before LostFocus.
        if (Editor is { } previous) _ = FinishAsync(previous);
        Editor = item == null ? null : _drafts.GetValueOrDefault(item) ?? new ProjectItemEditor(item, SaveAsync);
        UpdateNotice();
    }

    private async Task FinishAsync(ProjectItemEditor editor)
    {
        _drafts[editor.Item] = editor;
        await editor.CommitAsync();
        if (!editor.HasChanges) _drafts.Remove(editor.Item);
        UpdateNotice();
    }

    private async Task<bool> SaveAsync(ObservableProjectItem item, string name, string description)
    {
        var target = await _service.GetByIdAsync(item.Id);
        if (target == null) return false;
        target.Name = name;
        target.Description = description;
        return await _service.UpdateAsync(target);
    }
}
