using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Models.Entities.Knx;
using System;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ViewModels;

public sealed class StructureViewModel : ObservableRecipient
{
    private StructureSelection _selection = new(null);
    public StructureSelection Selection
    {
        get => _selection;
        private set => SetProperty(ref _selection, value);
    }

    private readonly IProjectItemRepository repository;

    public async Task SaveAsync(StructureFunction function, string name, StandardFunctionType type, string description)
    {
        var location = Selection.Location!;
        await repository.SaveFunctionAsync(location.Id, function.InstallationId, function.Id, name, type, description);
        if (Selection.Location == location)
            Selection = new StructureSelection(location, repository.GetFunctions);
    }

    public StructureViewModel(IProjectItemRepository repository)
    {
        this.repository = repository;
        WeakReferenceMessenger.Default.Register<StructureViewModel, CurrentProjectItemSenderMessage>(
            this, (recipient, message) => recipient.Selection = new StructureSelection(message.Value, repository.GetFunctions));
    }
}
