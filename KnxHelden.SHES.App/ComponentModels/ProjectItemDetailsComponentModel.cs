using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Models.Entities;
using Microsoft.Windows.ApplicationModel.Resources;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.ProjectItems;
using System.Collections.Generic;
using System.Linq;
using System;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed partial class ProjectItemDetailsComponentModel : ObservableRecipient
{
    private readonly IProjectItemService _service;
    private readonly ResourceLoader _resources;
    private readonly Dictionary<ObservableProjectItem, ProjectItemEditor> _drafts = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(RailMounted))]
    public partial ProjectItemEditor? Editor { get; private set; }

    public bool HasSelection => Editor != null;

    private readonly IProjectItemRepository _repository;

    public sealed record TypeOption(string Label, object Value);

    private Device? SelectedDevice => Editor?.Item.entity as Device;

    public string TypeSourceLabel => _resources.GetString("DeviceReview_Source_" +
        (SelectedDevice?.TypeSource?.ToString() ?? "Missing"));

    public string TypeConfidenceLabel => _resources.GetString("DeviceReview_Confidence_" +
        (SelectedDevice?.TypeStatus == DeviceTypeStatus.Ambiguous
            ? "Ambiguous" : SelectedDevice?.TypeConfidence?.ToString() ?? "Missing"));

    public bool CanConfirmType => SelectedDevice is { TypeSource: not DeviceTypeSource.Manual };

    public IReadOnlyList<TypeOption> GetTypes(ObservableProjectItem item)
    {
        if (item.entity is Device device)
            return Enum.GetValues<DeviceType>().Prepend(device.Type).Distinct()
                .Select(t => new TypeOption(_resources.GetString("ItemInfo_Device_" + t), t)).ToArray();

        return _repository.GetContainerTypes(item.entity)
            .Select(t => new TypeOption(_resources.GetString("ItemInfo_" +
                (t == typeof(ProjectItem) ? "Container" : t.Name)), t)).ToArray();
    }

    public void ChangeType(ObservableProjectItem item, TypeOption option)
    {
        if (item.entity is Device device)
        {
            var type = (DeviceType)option.Value;
            _repository.ChangeDeviceType(item.Id, type);
            device.TypeSource = DeviceTypeSource.Manual;
            device.TypeStatus = DeviceTypeStatus.Matched;
            device.TypeConfidence = null;
            item.DeviceDetails.Type = type;
            Select(item);
            return;
        }
        else
        {
            item.ReplaceContainer(_repository.ChangeContainerType(item.Id, (Type)option.Value));
        }
        WeakReferenceMessenger.Default.Send(new CurrentProjectItemSenderMessage(item));
    }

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

    public ProjectItemDetailsComponentModel(IProjectItemService service, ResourceLoader resources, IProjectItemRepository repository)
    {
        _resources = resources;
        _service = service;
        _repository = repository;
        WeakReferenceMessenger.Default.Register<ProjectItemDetailsComponentModel, CurrentProjectItemSenderMessage>(
            this, static (recipient, message) => recipient.Select(message.Value));
    }

    public void Select(ObservableProjectItem? item)
    {
        if (ReferenceEquals(Editor?.Item, item))
        {
            // Adding a child can restrict the types of the still-selected parent.
            OnPropertyChanged(nameof(Editor));
            return;
        }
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
