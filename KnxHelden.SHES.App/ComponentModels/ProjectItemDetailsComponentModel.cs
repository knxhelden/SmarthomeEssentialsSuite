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
using KnxHelden.SHES.Shared.Extensions;
using System.ComponentModel.DataAnnotations;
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

    public string GetTypeHeader(ObservableProjectItem item) => _resources.GetString(
        item.entity is Device ? "StructureView_ProjectItemDetails_DeviceType" : "ItemInfo_Type");

    public IReadOnlyList<TypeOption> GetBusTypes() =>
        Enum.GetValues<BusType>()
            .Select(t => new TypeOption(t switch
            {
                BusType.Unknown or BusType.Other => _resources.GetString("ItemInfo_Bus_" + t),
                _ => t.GetEnumAttribute<DisplayAttribute>()?.Name ?? t.ToString()
            }, t)).OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();

    public IReadOnlyList<TypeOption> GetTypes(ObservableProjectItem item)
    {
        if (item.entity is Device)
            return Enum.GetValues<DeviceType>()
                .Select(t => new TypeOption(_resources.GetString("ItemInfo_Device_" + t), t))
                .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();

        return _repository.GetContainerTypes(item.entity)
            .Select(t => new TypeOption(_resources.GetString("ItemInfo_" +
                (t == typeof(ProjectItem) ? "Container" : t.Name)), t)).ToArray();
    }

    public IReadOnlyList<Manufacturer> GetManufacturers() => _repository.GetManufacturers();

    public void ChangeManufacturer(Manufacturer manufacturer)
    {
        if (Editor?.Item.entity is not Device device || device.ManufacturerId == manufacturer.Id) return;
        _repository.ChangeManufacturer(device.Id, manufacturer.Id);
        device.ManufacturerId = manufacturer.Id;
        Editor.Item.DeviceDetails.Manufacturer = new ObservableManufacturer(manufacturer);
    }

    public void ChangeOrderNumber(string number)
    {
        if (Editor?.Item.entity is not Device device || device.OrderNumber == number) return;
        _repository.ChangeOrderNumber(device.Id, number);
        Editor.Item.DeviceDetails.OrderNumber = number;
    }

    public void ChangeType(ObservableProjectItem item, TypeOption option)
    {
        if (item.entity is Device device)
        {
            if (option.Value is BusType bus)
            {
                _repository.ChangeBusType(item.Id, bus);
                item.DeviceDetails.BusType = bus;
                Select(item);
                return;
            }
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
