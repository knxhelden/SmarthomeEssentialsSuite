using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.ProjectItems;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed partial class ProjectItemDetailsComponentModel : ObservableRecipient
{
    private readonly IProjectItemService _service;
    private ObservableProjectItem? _item;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    public bool HasSelection => _item != null;

    public ProjectItemDetailsComponentModel(IProjectItemService service)
    {
        _service = service;
        WeakReferenceMessenger.Default.Register<ProjectItemDetailsComponentModel, CurrentProjectItemSenderMessage>(
            this, static (recipient, message) => recipient.Select(message.Value));
    }

    private void Select(ObservableProjectItem? item)
    {
        if (ReferenceEquals(_item, item)) return;
        _item = item;
        Name = item?.Name ?? string.Empty;
        Description = item?.Description ?? string.Empty;
        SaveFailed = false;
        OnPropertyChanged(nameof(HasSelection));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private bool CanSave() => HasSelection && !string.IsNullOrWhiteSpace(Name);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (_item is not { } item) return;
        var name = Name;
        var description = Description;
        SaveFailed = false;

        // Keep the tree unchanged until the database accepts the edit.
        var target = await _service.GetByIdAsync(item.Id);
        if (target != null)
        {
            target.Name = name;
            target.Description = description;
            if (await _service.UpdateAsync(target))
            {
                item.Name = name;
                item.Description = description;
                return;
            }
        }

        if (ReferenceEquals(item, _item)) SaveFailed = true;
    }
}
