using KnxHelden.SHES.Data.Repositories.ProjectItems;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.Models.Attributes;
using Microsoft.Windows.ApplicationModel.Resources;
using KnxHelden.SHES.Models;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Extensions;
using KnxHelden.SHES.Models.Helpers;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.ProjectItems;
using KnxHelden.SHES.Shared.Extensions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ComponentModels
{
    public sealed class ProjectTreeComponentModel : ObservableRecipient
    {
        private readonly IProjectItemService _projectItemService;
        private readonly IProjectItemRepository _repository;
        private readonly ResourceLoader _resources;

        #region --- Properties ---

        private ObservableProject? _currentProject;
        public ObservableProject? CurrentProject
        {
            get => _currentProject;
            private set
            {
                SetProperty(ref _currentProject, value);
            }
        }

        public ObservableCollection<ObservableProjectItem> ProjectItems { get; } = new ObservableCollection<ObservableProjectItem>();

        public ObservableCollection<ProjectItemTypeInfo> RestrictedProjectItemInfos { get; } = new ObservableCollection<ProjectItemTypeInfo>();

        private ObservableProjectItem? SelectedProjectItem => SelectedNode as ObservableProjectItem;
        private IStructureNode? _selectedNode;
        public IStructureNode? SelectedNode
        {
            get => _selectedNode;
            set
            {
                SetProperty(ref _selectedNode, value);
                this.UpdateProjectItemTypes();

                AddProjectItemDialogCommand.NotifyCanExecuteChanged();
                DeleteProjectItemCommand.NotifyCanExecuteChanged();

                // Set current project item
                WeakReferenceMessenger.Default.Send(new CurrentProjectItemSenderMessage(SelectedProjectItem));
            }
        }

        private ProjectItemTypeInfo? _newProjectItemType;
        public ProjectItemTypeInfo? NewProjectItemType
        {
            get => _newProjectItemType;
            set
            {
                SetProperty(ref _newProjectItemType, value);
                OnPropertyChanged(nameof(this.NewProjectItemDialogHasErrors));
            }
        }

        private string _newProjectItemName = string.Empty;
        public string NewProjectItemName
        {
            get => _newProjectItemName;
            set
            {
                SetProperty(ref _newProjectItemName, value);
                OnPropertyChanged(nameof(this.NewProjectItemDialogHasErrors));
            }
        }

        public bool NewProjectItemDialogHasErrors
        {
            get => this.NewProjectItemType == null || string.IsNullOrEmpty(this.NewProjectItemName);
        }

        private bool _isTreeLoading = true;
        public bool IsTreeLoading
        {
            get => _isTreeLoading;
            set => SetProperty(ref _isTreeLoading, value);
        }

        public IAsyncRelayCommand AddProjectItemDialogCommand { get; }
        public IAsyncRelayCommand AddProjectItemCommand { get; }
        public IAsyncRelayCommand DeleteProjectItemCommand { get; }

        #endregion

        #region --- Constructor ---

        public ProjectTreeComponentModel(IProjectItemService projectItemService, ResourceLoader resources, IProjectItemRepository repository)
        {
            _resources = resources;
            _repository = repository;
            this._projectItemService = projectItemService;

            // Commands
            AddProjectItemDialogCommand = new AsyncRelayCommand<ContentDialog>(AddProjectItemDialog, CanAddProjectItemDialog);
            AddProjectItemCommand = new AsyncRelayCommand(AddProjectItem);
            DeleteProjectItemCommand = new AsyncRelayCommand<ContentDialog>(DeleteProjectItem, _ => SelectedProjectItem != null);

            // Messages
            CurrentProject = WeakReferenceMessenger.Default.Send<CurrentProjectRequestMessage>();
        }

        #endregion

        #region --- Events ---

        public async void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (CurrentProject is null)
            {
                IsTreeLoading = false;
                return;
            }
            var projectItems = await this._projectItemService.GetItemsForProjectAsync(this.CurrentProject, true);
            var functions = await _repository.GetProjectFunctionsAsync(CurrentProject.Id);
            foreach (var item in projectItems.Traverse(pi => pi.Children))
                if (functions.Contains(item.Id) && item.entity is not Device)
                    item.SetFunctions(functions[item.Id].ToArray());
            // The user may have closed or switched projects while the tree was loading.
            if (sender is FrameworkElement { IsLoaded: false } ||
                WeakReferenceMessenger.Default.Send<CurrentProjectRequestMessage>().Response?.Id != CurrentProject.Id)
                return;
            this.ProjectItems.Clear();
            this.ProjectItems.AddRange(projectItems);
            this.SelectedNode = projectItems.FirstOrDefault();
            this.IsTreeLoading = false;
        }

        #endregion

        #region --- Commands ---

        /// <summary>Opens the dialog to add a project item.</summary>
        /// <param name="dialog">The dialog.</param>
        private async Task AddProjectItemDialog(ContentDialog? dialog)
        {
            if (dialog != null) await dialog.ShowAsync();
        }

        private bool CanAddProjectItemDialog(ContentDialog? dialog)
        {
            return this.RestrictedProjectItemInfos.Count > 0;
        }

        /// <summary>
        /// Adds a new project item as child of the selected project item.
        /// </summary>
        private async Task AddProjectItem()
        {
            if (SelectedProjectItem is not { } parent || NewProjectItemType is null) return;
            ObservableProjectItem item = new ObservableProjectItem(ReflectionHelper.GetInstance<ProjectItem>(this.NewProjectItemType.FullName));
            item.entity.ProjectId = parent.entity.ProjectId;
            item.entity.ParentId = parent.Id;
            item.Name = this.NewProjectItemName;

            // Insert new project item
            if (!await _projectItemService.CreateAsync(item)) return;

            // Loads the item again from the database to ensure that all properties are filled correctly
            item = await this._projectItemService.GetByIdAsync(item.Id);

            // Add new project item to project tree
            parent.Children.Add(item);
            DeleteProjectItemCommand.NotifyCanExecuteChanged();

            // Causes the DataGrid to be reloaded with the new item
            WeakReferenceMessenger.Default.Send(new CurrentProjectItemSenderMessage(this.SelectedProjectItem));

            // Clear form
            this.NewProjectItemType = null;
            this.NewProjectItemName = string.Empty;
        }

        /// <summary>
        /// Deletes the selected project item.
        /// </summary>
        private async Task DeleteProjectItem(ContentDialog? dialog)
        {
            if (dialog is null || SelectedProjectItem is not { } selected) return;
            var parent = selected.entity.ParentId is { } parentId
                ? ProjectItems.Traverse(pi => pi.Children).FirstOrDefault(pi => pi.Id == parentId)
                : null;
            var siblings = parent?.Children ?? ProjectItems;
            if (!siblings.Contains(selected)) return;

            var type = selected.entity.GetType().GetAttributeValue((ProjectItemInfoAttribute info) => info.DisplayName);
            dialog.Title = string.Format(_resources.GetString("ItemDelete_Question"), type, selected.Name);
            dialog.Content = _resources.GetString("ItemDelete_Warning");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            if (!await _projectItemService.DeleteAsync(selected))
            {
                WeakReferenceMessenger.Default.Send(new AppBarSenderMessage(new AppInfoBarViewModel
                {
                    IsOpen = true,
                    Severity = InfoBarSeverity.Error,
                    Title = _resources.GetString("MainView_AppBar_Error"),
                    Message = _resources.GetString("ProjectView_AppBar_WriteFailed")
                }));
                return;
            }
            siblings.Remove(selected);
            SelectedNode = parent ?? ProjectItems.FirstOrDefault();
        }

        #endregion

        private void UpdateProjectItemTypes()
        {
            this.RestrictedProjectItemInfos.Clear();

            if (this.SelectedProjectItem != null)
            {
                this.RestrictedProjectItemInfos.AddRange(this.SelectedProjectItem?.entity.GetRestrictChildrenInfos());
            }
        }
    }
}
