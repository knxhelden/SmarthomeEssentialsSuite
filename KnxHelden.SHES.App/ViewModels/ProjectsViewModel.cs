using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.Knx;
using KnxHelden.SHES.Services.Projects;
using KnxHelden.SHES.Shared.Extensions;
using KnxHelden.SHES.Shared.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace KnxHelden.SHES.App.ViewModels
{
    public sealed class ProjectsViewModel : ObservableRecipient
    {
        private readonly ResourceLoader _resourceLoader;
        private readonly IProjectService _projectService;
        private readonly IKnxImportService _knxImportService;

        #region --- Properties: Project List ---

        public ObservableCollection<ObservableProject> ProjectList { get; set; } = new ObservableCollection<ObservableProject>();

        private ObservableProject newProject = new ObservableProject(new Project());
        public ObservableProject NewProject
        {
            get => newProject;
            set => SetProperty(ref newProject, value);
        }

        private ObservableProject? _selectedProject;
        public ObservableProject? SelectedProject
        {
            get => _selectedProject;
            set
            {
                SetProperty(ref _selectedProject, value);
                OnPropertyChanged(nameof(IsProjectSelected));
                OpenProjectCommand.NotifyCanExecuteChanged();
                DeleteProjectCommand.NotifyCanExecuteChanged();
            }
        }

        public bool IsProjectSelected => _selectedProject != null;

        private bool _isProjectEditable;
        public bool IsProjectEditable
        {
            get => _isProjectEditable;
            set => SetProperty(ref _isProjectEditable, value);
        }

        public IAsyncRelayCommand OpenAddProjectDialogCommand { get; }
        public IAsyncRelayCommand AddProjectCommand { get; }
        public IRelayCommand OpenProjectCommand { get; }
        public IAsyncRelayCommand DeleteProjectCommand { get; }
        public IRelayCommand EnableProjectEditingCommand { get; }
        public IAsyncRelayCommand UpdateProjectCommand { get; }


        #endregion

        #region --- Properties: Knx Import ---

        private StorageFile? _knxProject;
        public StorageFile? KnxProject
        {
            get => _knxProject;
            private set
            {
                SetProperty(ref _knxProject, value);
            }
        }

        private bool _isKnxProjectProtected;
        public bool IsKnxProjectProtected
        {
            get => _isKnxProjectProtected;
            private set
            {
                SetProperty(ref _isKnxProjectProtected, value);
                OnPropertyChanged(nameof(ImportProjectDialogHasErrors));
            }
        }

        private string _knxProjectPassword = string.Empty;
        public string KnxProjectPassword
        {
            get => _knxProjectPassword;
            set
            {
                SetProperty(ref _knxProjectPassword, value);
                OnPropertyChanged(nameof(ImportProjectDialogHasErrors));
            }
        }

        private bool _importKnxStructure = true;
        public bool ImportKnxStructure
        {
            get => _importKnxStructure;
            set => SetProperty(ref _importKnxStructure, value);
        }

        private bool _importKnxDevices = true;
        public bool ImportKnxDevices
        {
            get => _importKnxDevices;
            set => SetProperty(ref _importKnxDevices, value);
        }

        public IAsyncRelayCommand ImportKnxProjectDialogCommand { get; }

        public bool ImportProjectDialogHasErrors
        {
            get => IsKnxProjectProtected && string.IsNullOrEmpty(KnxProjectPassword);
        }

        #endregion

        #region --- Constructor ---

        public ProjectsViewModel(ResourceLoader resourceLoader, IProjectService projectService, IKnxImportService knxImportService)
        {
            // Services
            _resourceLoader = resourceLoader;
            _projectService = projectService;
            _knxImportService = knxImportService;

            // Commands
            OpenAddProjectDialogCommand = new AsyncRelayCommand<ContentDialog>(dialog => OpenAddProjectDialog(dialog ?? throw new ArgumentNullException(nameof(dialog))));
            AddProjectCommand = new AsyncRelayCommand(AddProject);
            OpenProjectCommand = new RelayCommand(OpenProject, CanOpenProject);
            EnableProjectEditingCommand = new RelayCommand(EnableProjectEditing, CanEnableProjectEditing);
            UpdateProjectCommand = new AsyncRelayCommand(UpdateProject);
            DeleteProjectCommand = new AsyncRelayCommand(DeleteProject, CanDeleteProject);
            ImportKnxProjectDialogCommand = new AsyncRelayCommand<ContentDialog>(dialog => ImportKnxProjectDialog(dialog ?? throw new ArgumentNullException(nameof(dialog))));
        }

        #endregion

        #region --- Events ---

        public async void OnLoaded(object sender, RoutedEventArgs e)
        {
            ProjectList.AddRange(await _projectService.GetAllAsync());
        }

        #endregion

        #region --- Commands ---

        public async Task UpdateProject()
        {
            if (SelectedProject is not { } project) return;
            if (!await _projectService.UpdateAsync(project))
            {
                ShowPersistenceError();
                return;
            }
            IsProjectEditable = false;
        }

        private async Task OpenAddProjectDialog(ContentDialog dialog)
        {
            NewProject = new ObservableProject(new Project());
            await dialog.ShowAsync();
        }

        private async Task AddProject()
        {
            // Add project
            if (!await _projectService.CreateAsync(NewProject))
            {
                ShowPersistenceError();
                return;
            }
            ProjectList.Add(NewProject);

            WeakReferenceMessenger.Default.Send(new AppBarSenderMessage(new AppInfoBarViewModel
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Success,
                Title = _resourceLoader.GetString("MainView_AppBar_Success"),
                Message = _resourceLoader.GetString("ProjectView_AppBar_ProjectAdded")
            }));
        }

        private void ShowPersistenceError()
        {
            WeakReferenceMessenger.Default.Send(new AppBarSenderMessage(new AppInfoBarViewModel
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Error,
                Title = _resourceLoader.GetString("MainView_AppBar_Error"),
                Message = _resourceLoader.GetString("ProjectView_AppBar_WriteFailed")
            }));
        }

        private bool CanOpenProject()
        {
            return SelectedProject != null;
        }

        private void OpenProject()
        {
            // Set current project
            WeakReferenceMessenger.Default.Send(new CurrentProjectSenderMessage(this.SelectedProject));
        }

        private bool CanEnableProjectEditing()
        {
            return IsProjectSelected;
        }

        private void EnableProjectEditing()
        {
            IsProjectEditable = true;
        }

        private bool CanDeleteProject()
        {
            return SelectedProject != null;
        }

        private async Task DeleteProject()
        {
            if (SelectedProject is not { } project) return;
            if (!await _projectService.DeleteAsync(project))
            {
                ShowPersistenceError();
                return;
            }
            SelectedProject = null;
            IsProjectEditable = false;

            ProjectList.Remove(project);
            WeakReferenceMessenger.Default.Send(new CurrentProjectSenderMessage(null));

            WeakReferenceMessenger.Default.Send(new AppBarSenderMessage(new AppInfoBarViewModel
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Success,
                Title = _resourceLoader.GetString("MainView_AppBar_Success"),
                Message = _resourceLoader.GetString("ProjectView_AppBar_ProjectDeleted")
            }));
        }

        private async Task ImportKnxProjectDialog(ContentDialog dialog)
        {
            var filePicker = new FileOpenPicker();

            // Get the current window's HWND by passing in the Window object
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);

            // Associate the HWND with the file picker
            WinRT.Interop.InitializeWithWindow.Initialize(filePicker, hwnd);

            filePicker.ViewMode = PickerViewMode.List;
            filePicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            filePicker.FileTypeFilter.Add(".knxproj");
            filePicker.CommitButtonText = _resourceLoader.GetString("ProjectView_KnxImport_FilePicker_ImportButtonText");
            KnxProject = await filePicker.PickSingleFileAsync();

            if (this.KnxProject != null)
            {
                KnxProjectPassword = string.Empty;
                try
                {
                    IsKnxProjectProtected = await _knxImportService.ProtectionCheckAsync(KnxProject.Path);
                }
                catch (Exception)
                {
                    ShowImportMessage(InfoBarSeverity.Error, _resourceLoader.GetString("KnxImport_InvalidArchive"));
                    return;
                }
                try
                {
                    if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                        await ImportKnxProject();
                }
                finally
                {
                    KnxProjectPassword = string.Empty;
                }
            }
        }

        private async Task ImportKnxProject()
        {
            if (KnxProject is null) return;
            var options = new KnxImportOptions {
                ImportStructure = ImportKnxStructure,
                ImportDevices = ImportKnxDevices
            };

            var result = await this._knxImportService.ImportProjectAsync(this.KnxProject.Path, options, KnxProjectPassword);

            if (result.Successful)
            {
                ProjectList.Add(result.Data.Project);
                var analysis = result.Data.Analysis;
                var summary = result.Data.Warnings.GroupBy(w => w.Code)
                    .Select(group => $"{_resourceLoader.GetString("KnxImport_" + group.Key)} ({group.Count()})").ToList();
                if (options.ImportDevices)
                {
                    summary.Add(string.Format(_resourceLoader.GetString("KnxAnalysis_Summary"),
                        analysis.Signals.Count, analysis.Suggestions.Count));
                    summary.AddRange(analysis.Findings.GroupBy(f => f.Kind)
                        .Select(group => $"{_resourceLoader.GetString("KnxAnalysis_" + group.Key)} ({group.Count()})"));
                }
                if (summary.Count > 0)
                {
                    var warning = result.Data.Warnings.Count > 0 || analysis.Findings.Any(f =>
                        f.Kind != KnxHelden.SHES.Knx.KnxFindingKind.UnusedAddress);
                    ShowImportMessage(warning ? InfoBarSeverity.Warning : InfoBarSeverity.Informational,
                        string.Join(", ", summary));
                }
            }
            else
            {
                ShowImportMessage(InfoBarSeverity.Error, result.ErrorMessage);
            }
        }

        private void ShowImportMessage(InfoBarSeverity severity, string message)
        {
            WeakReferenceMessenger.Default.Send(new AppBarSenderMessage(new AppInfoBarViewModel
            {
                IsOpen = true,
                Severity = severity,
                Title = _resourceLoader.GetString(severity switch
                {
                    InfoBarSeverity.Warning => "MainView_AppBar_Warning",
                    InfoBarSeverity.Informational => "MainView_AppBar_Info",
                    _ => "MainView_AppBar_Error"
                }),
                Message = message
            }));
        }

        #endregion
    }
}
