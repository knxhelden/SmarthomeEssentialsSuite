using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Observables;

namespace KnxHelden.SHES.App.ViewModels;

public sealed class StructureViewModel : ObservableRecipient
{
    private StructureSelection _selection = new(null);
    public StructureSelection Selection
    {
        get => _selection;
        private set => SetProperty(ref _selection, value);
    }

    public StructureViewModel(IProjectItemRepository repository)
    {
        WeakReferenceMessenger.Default.Register<StructureViewModel, CurrentProjectItemSenderMessage>(
            this, (recipient, message) => recipient.Selection = new StructureSelection(message.Value, repository.GetFunctions));
    }
}
