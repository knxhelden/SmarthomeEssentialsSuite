using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Models.Entities.Knx;
using System;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ViewModels;

public sealed class StructureViewModel : ObservableRecipient
{
    private ObservableProject? currentProject;
    public bool CanAssignDeviceTypes => currentProject != null &&
        Selection.Location?.entity.ProjectId == currentProject.Id && Selection.Devices.Count > 0;

    public DeviceTypePreparation? PrepareDeviceTypes() =>
        DeviceTypePreparation.Create(currentProject, Selection);

    private StructureSelection _selection = new(null);
    public StructureSelection Selection
    {
        get => _selection;
        private set
        {
            if (SetProperty(ref _selection, value)) OnPropertyChanged(nameof(CanAssignDeviceTypes));
        }
    }

    private readonly IProjectItemRepository repository;

    private readonly System.Threading.SemaphoreSlim writes = new(1);

    public async Task SaveAsync(ObservableProjectItem location, StructureFunction function)
    {
        await writes.WaitAsync();
        try
        {
            await repository.SaveFunctionAsync(location.Id, function.InstallationId, function.Id,
                function.Name, function.StandardType, function.Description ?? string.Empty);
        }
        finally
        {
            writes.Release();
        }
    }

    public void RefreshFunctions(ObservableProjectItem location)
    {
        if (Selection.Location == location)
            Selection = new StructureSelection(location, repository.GetFunctions);
        else
            location.SetFunctions(repository.GetFunctions(location.Id));
    }
    public StructureViewModel(IProjectItemRepository repository)
    {
        this.repository = repository;
        currentProject = WeakReferenceMessenger.Default.Send<CurrentProjectRequestMessage>().Response;
        WeakReferenceMessenger.Default.Register<StructureViewModel, CurrentProjectSenderMessage>(
            this, static (recipient, message) =>
            {
                recipient.currentProject = message.Value;
                recipient.OnPropertyChanged(nameof(CanAssignDeviceTypes));
            });
        WeakReferenceMessenger.Default.Register<StructureViewModel, CurrentProjectItemSenderMessage>(
            this, (recipient, message) => recipient.Selection = new StructureSelection(message.Value, repository.GetFunctions));
    }
}
