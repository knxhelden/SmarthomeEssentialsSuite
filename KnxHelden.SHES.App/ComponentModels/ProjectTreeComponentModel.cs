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
    public sealed partial class ProjectItemRow : ObservableObject
    {
        public IReadOnlyList<ProjectItemTypeInfo> Types { get; }
        public IReadOnlyList<KnxInstallation> Installations { get; }
        private readonly ProjectItemTypeInfo functionOption;

        [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowInstallation))]
        public partial ProjectItemTypeInfo? Type { get; set; }
        [ObservableProperty]
        public partial string Name { get; set; } = string.Empty;
        [ObservableProperty]
        public partial KnxInstallation? Installation { get; set; }
        [ObservableProperty]
        public partial bool CanRemove { get; set; }
        public bool ShowInstallation => Type == functionOption && Installations.Count > 1;

        public ProjectItemRow(IReadOnlyList<ProjectItemTypeInfo> types, IReadOnlyList<KnxInstallation> installations,
            ProjectItemTypeInfo functionOption)
        {
            Types = types;
            Installations = installations;
            Installation = installations.FirstOrDefault();
            this.functionOption = functionOption;
        }
    }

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
        private IReadOnlyList<KnxInstallation> installations = [];
        public ObservableCollection<ProjectItemRow> Rows { get; } = [];
        public bool CanRemove => Rows.Count > 1;
        public bool CanAdd => Rows.Count > 0 && Rows.All(row => row.Type != null &&
            !string.IsNullOrWhiteSpace(row.Name) && (row.Type != functionOption || row.Installation != null));

        private void InsertRow(int index)
        {
            var row = new ProjectItemRow(RestrictedProjectItemInfos, installations, functionOption);
            row.PropertyChanged += RowChanged;
            Rows.Insert(index, row);
            RowsChanged();
        }

        public void InsertAfter(ProjectItemRow row) => InsertRow(Rows.IndexOf(row) + 1);

        public void RemoveRow(ProjectItemRow row)
        {
            row.PropertyChanged -= RowChanged;
            Rows.Remove(row);
            RowsChanged();
        }

        private void RowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
            OnPropertyChanged(nameof(CanAdd));

        private void RowsChanged()
        {
            OnPropertyChanged(nameof(CanAdd));
            foreach (var row in Rows) row.CanRemove = CanRemove;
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
            installations = _repository.GetInstallations(parent.Id);
            Rows.Clear();
            InsertRow(0);
            await dialog.ShowAsync();
        }

        private bool CanAddProjectItemDialog(ContentDialog? dialog)
        {
            return this.RestrictedProjectItemInfos.Count > 0;
        }

        public async Task AddProjectItemsAsync()
        {
            if (SelectedProjectItem is not { } parent || !CanAdd) throw new InvalidOperationException();
            var initialCount = Rows.Count;
            try
            {
                // Remove committed rows so retrying a failed batch cannot insert them twice.
                foreach (var row in Rows.ToArray())
                {
                    if (row.Type == functionOption)
                    {
                        if (parent.entity is Device || row.Installation == null) throw new InvalidOperationException();
                        await _repository.SaveFunctionAsync(parent.Id, row.Installation.Id, null, row.Name.Trim(), StandardFunctionType.Custom);
                        RemoveRow(row);
                        continue;
                    }

                    var item = new ObservableProjectItem(ReflectionHelper.GetInstance<ProjectItem>(row.Type!.FullName));
                    item.entity.ProjectId = parent.entity.ProjectId;
                    item.entity.ParentId = parent.Id;
                    item.Name = row.Name.Trim();
                    if (!await _projectItemService.CreateAsync(item)) throw new InvalidOperationException();
                    RemoveRow(row);
                    parent.Children.Add(await _projectItemService.GetByIdAsync(item.Id) ?? item);
                }
            }
            finally
            {
                if (Rows.Count != initialCount)
                {
                    DeleteProjectItemCommand.NotifyCanExecuteChanged();
                    WeakReferenceMessenger.Default.Send(new CurrentProjectItemSenderMessage(parent));
                }
            }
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
