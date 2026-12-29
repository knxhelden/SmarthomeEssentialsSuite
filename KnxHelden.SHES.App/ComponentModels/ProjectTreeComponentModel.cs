using KnxHelden.SHES.Data.Repositories.ProjectItems;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.Models.Entities.Knx;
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
                if (SelectedProjectItem != null) SelectedProjectItem.PropertyChanged -= OnItemChanged;
                SetProperty(ref _selectedNode, value);
                if (SelectedProjectItem != null) SelectedProjectItem.PropertyChanged += OnItemChanged;
                this.UpdateProjectItemTypes();

                AddProjectItemDialogCommand.NotifyCanExecuteChanged();
                DeleteProjectItemCommand.NotifyCanExecuteChanged();

                // Set current project item
                var location = value is StructureFunction function
                    ? ProjectItems.Traverse(item => item.Children).FirstOrDefault(item => item.TreeChildren.Contains(function))
                    : SelectedProjectItem;
                WeakReferenceMessenger.Default.Send(new CurrentProjectItemSenderMessage(location));
            }
        }

        private readonly ProjectItemTypeInfo functionOption;
        public IReadOnlyList<KnxInstallation> Installations { get; private set; } = [];
        public KnxInstallation? Installation { get; set; }
        public bool ShowInstallation => NewProjectItemType == functionOption && Installations.Count > 1;

        private ProjectItemTypeInfo? _newProjectItemType;
        public ProjectItemTypeInfo? NewProjectItemType
        {
            get => _newProjectItemType;
            set
            {
                SetProperty(ref _newProjectItemType, value);
                OnPropertyChanged(nameof(ShowInstallation));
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
            get => this.NewProjectItemType == null || string.IsNullOrWhiteSpace(this.NewProjectItemName);
        }

        private bool _isTreeLoading = true;
        public bool IsTreeLoading
        {
            get => _isTreeLoading;
            set => SetProperty(ref _isTreeLoading, value);
        }

        public IAsyncRelayCommand AddProjectItemDialogCommand { get; }
        public IAsyncRelayCommand DeleteProjectItemCommand { get; }

        #endregion

        #region --- Constructor ---

        public ProjectTreeComponentModel(IProjectItemService projectItemService, ResourceLoader resources, IProjectItemRepository repository)
        {
            _resources = resources;
            functionOption = new ProjectItemTypeInfo { DisplayName = resources.GetString("Function_Option") };
            _repository = repository;
            this._projectItemService = projectItemService;

            // Commands
            AddProjectItemDialogCommand = new AsyncRelayCommand<ContentDialog>(AddProjectItemDialog, CanAddProjectItemDialog);
            DeleteProjectItemCommand = new AsyncRelayCommand<ContentDialog>(DeleteProjectItem, _ => SelectedNode != null);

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
            if (dialog == null || SelectedProjectItem is not { } parent) return;
            NewProjectItemType = null;
            NewProjectItemName = string.Empty;
            Installations = _repository.GetInstallations(parent.Id);
            OnPropertyChanged(nameof(Installations));
            Installation = Installations.FirstOrDefault();
            OnPropertyChanged(nameof(Installation));
            await dialog.ShowAsync();
        }

        private bool CanAddProjectItemDialog(ContentDialog? dialog)
        {
            return this.RestrictedProjectItemInfos.Count > 0;
        }

        /// <summary>
        /// Adds a new project item as child of the selected project item.
        /// </summary>
        public async Task AddProjectItemAsync()
        {
            if (SelectedProjectItem is not { } parent || NewProjectItemType is null || NewProjectItemDialogHasErrors) return;
            if (NewProjectItemType == functionOption)
            {
                if (parent.entity is Device || Installation == null) throw new InvalidOperationException();
                await _repository.SaveFunctionAsync(parent.Id, Installation.Id, null, NewProjectItemName, StandardFunctionType.Custom);
                WeakReferenceMessenger.Default.Send(new CurrentProjectItemSenderMessage(SelectedProjectItem));
                return;
            }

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
            if (dialog is null || SelectedNode is not { } selected) return;
            var parent = ProjectItems.Traverse(pi => pi.Children)
                .FirstOrDefault(item => item.TreeChildren.Contains(selected));
            if (parent == null && (selected is not ObservableProjectItem root || !ProjectItems.Contains(root))) return;

            var type = selected is ObservableProjectItem item
                ? item.entity.GetType().GetAttributeValue((ProjectItemInfoAttribute info) => info.DisplayName)
                : functionOption.DisplayName;
            dialog.Title = string.Format(_resources.GetString("ItemDelete_Question"), type, selected.Name);
            dialog.Content = _resources.GetString("ItemDelete_Warning");
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            bool deleted;
            try
            {
                deleted = selected switch
                {
                    ObservableProjectItem projectItem => await _projectItemService.DeleteAsync(projectItem),
                    StructureFunction function when parent != null => await _repository.DeleteFunctionAsync(parent.Id, function.Id),
                    _ => false
                };
            }
            catch (Exception)
            {
                deleted = false;
            }
            if (!deleted)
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
            if (selected is ObservableProjectItem child)
                (parent?.Children ?? ProjectItems).Remove(child);
            else
                parent?.TreeChildren.Remove(selected);
            SelectedNode = parent ?? ProjectItems.FirstOrDefault();
        }

        #endregion

        private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(ObservableProjectItem.Icon))
            {
                UpdateProjectItemTypes();
                AddProjectItemDialogCommand.NotifyCanExecuteChanged();
            }
        }

        private void UpdateProjectItemTypes()
        {
            this.RestrictedProjectItemInfos.Clear();

            if (this.SelectedProjectItem != null)
            {
                this.RestrictedProjectItemInfos.AddRange(SelectedProjectItem.entity.GetRestrictChildrenInfos());
                if (SelectedProjectItem.entity is not Device)
                    RestrictedProjectItemInfos.Add(functionOption);
            }
        }
    }
}
