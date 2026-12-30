using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.Knx;
using KnxHelden.SHES.Services.Projects;
using KnxHelden.SHES.Shared.Extensions;
using KnxHelden.SHES.Shared.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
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

        private readonly List<ObservableProject> projects = new();
        private string searchText = string.Empty;

        public string SearchText
        {
            get => searchText;
            set
            {
                if (SetProperty(ref searchText, value)) RefreshProjects();
            }
        }

        public ObservableProject[] VisibleProjects { get; private set; } = [];
        public bool NoMatches => SearchText.Length > 0 && VisibleProjects.Length == 0;

        public void RefreshProjects()
        {
            VisibleProjects = projects.Where(project =>
                project.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                project.Number.Contains(SearchText, StringComparison.OrdinalIgnoreCase)).ToArray();
            OnPropertyChanged(nameof(VisibleProjects));
            OnPropertyChanged(nameof(NoMatches));
        }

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

        public IAsyncRelayCommand OpenAddProjectDialogCommand { get; }
        public IAsyncRelayCommand AddProjectCommand { get; }
        public IRelayCommand OpenProjectCommand { get; }
        public IAsyncRelayCommand DeleteProjectCommand { get; }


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

        public IAsyncRelayCommand ImportKnxProjectDialogCommand { get; }

        private bool _isNewImport;
        public bool IsNewImport
        {
            get => _isNewImport;
            private set
            {
                SetProperty(ref _isNewImport, value);
                OnPropertyChanged(nameof(ImportProjectDialogHasErrors));
            }
        }

        private string _importNumber = string.Empty;
        public string ImportNumber
        {
            get => _importNumber;
            set
            {
                SetProperty(ref _importNumber, value);
                OnPropertyChanged(nameof(ImportProjectDialogHasErrors));
            }
        }

        public bool ImportProjectDialogHasErrors
        {
            get => (IsNewImport && !KnxImportOptions.IsValidNumber(ImportNumber))
                || (IsKnxProjectProtected && string.IsNullOrEmpty(KnxProjectPassword));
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
            DeleteProjectCommand = new AsyncRelayCommand<ContentDialog>(DeleteProject, _ => IsProjectSelected);
            ImportKnxProjectDialogCommand = new AsyncRelayCommand<ContentDialog>(dialog => ImportKnxProjectDialog(dialog ?? throw new ArgumentNullException(nameof(dialog))));
        }

        #endregion

        #region --- Events ---

        public async void OnLoaded(object sender, RoutedEventArgs e)
        {
            var projects = await _projectService.GetAllAsync();
            var active = WeakReferenceMessenger.Default.Send<CurrentProjectRequestMessage>().Response;
            this.projects.Clear();
            foreach (var project in projects)
                this.projects.Add(active != null && active.Id == project.Id ? active : project);
            RefreshProjects();
        }

        #endregion

        #region --- Commands ---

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
            projects.Add(NewProject);
            RefreshProjects();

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

        private async Task DeleteProject(ContentDialog? dialog)
        {
            if (dialog == null || SelectedProject is not { } project) return;
            dialog.Content = string.Format(_resourceLoader.GetString("ProjectDelete_Question"), project.Name, project.Number);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            if (!await _projectService.DeleteAsync(project))
            {
                ShowPersistenceError();
                return;
            }
            SelectedProject = null;

            projects.Remove(project);
            RefreshProjects();
            var active = WeakReferenceMessenger.Default.Send<CurrentProjectRequestMessage>().Response;
            if (active?.Id == project.Id)
                WeakReferenceMessenger.Default.Send(new CurrentProjectSenderMessage(null));

            WeakReferenceMessenger.Default.Send(new AppBarSenderMessage(new AppInfoBarViewModel
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Success,
                Title = _resourceLoader.GetString("MainView_AppBar_Success"),
                Message = _resourceLoader.GetString("ProjectView_AppBar_ProjectDeleted")
            }));
        }

        internal async Task ImportKnxProjectDialog(ContentDialog dialog, ObservableProject? target = null)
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
                    IsNewImport = target == null;
                    ImportNumber = string.Empty;
                    if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
                    if (target == null) await ImportKnxProject();
                    else await ReviewImportAsync(target, dialog.XamlRoot);
                }
                finally
                {
                    KnxProjectPassword = string.Empty;
                }
            }
        }

        private async Task ReviewImportAsync(ObservableProject target, XamlRoot root)
        {
            if (KnxProject == null || App.MainWindow is not MainView window) return;
            string Text(string key) => _resourceLoader.GetString("Revision_" + key);
            var path = KnxProject.Path;
            var password = KnxProjectPassword;
            var services = App.Services;
            try
            {
                KnxReimport? plan = null;
                EtsFile? source = null;
                await window.RunImportAsync(async progress =>
                {
                    var file = await EtsFile.ReadAsync(path, password, new EtsImportOptions { Progress = progress });
                    source = file;
                    progress.Report(75);
                    plan = await Task.Run(async () =>
                    {
                        using var scope = services.CreateScope();
                        return await KnxReimport.PreviewAsync(scope.ServiceProvider.GetRequiredService<ShesDbContext>(), target.Id, file);
                    });
                    return new KnxImportResult();
                }, finish: false);
                if (plan == null || source == null) return;

                var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
                void Line(string message) => panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
                Line($"{source.Project.Name} → {target.Name}");
                if (plan.Legacy && !plan.MappingInvalid) Line(Text("Legacy"));
                Line(plan.MappingInvalid ? Text("MappingInvalid") : plan.Identical ? Text("Identical") : plan.CanApply ? Text("Explain") : Text("Blocked"));
                var counts = plan.Changes.GroupBy(c => c.Change).Select(g => $"{Text(g.Key.ToString())} {g.Count()}");
                Line($"{Text("Unchanged")} {plan.Unchanged} · {Text("Warnings")} {plan.Warnings.Count}\n" +
                    string.Join(" · ", counts));
                var details = plan.Changes.OrderByDescending(c => c.Change == ImportChange.Conflict)
                    .Select(c => $"{Text(c.Change.ToString())} · {c.Description}")
                    .Concat(plan.Warnings.GroupBy(w => w.Code)
                        .Select(g => $"{_resourceLoader.GetString("KnxImport_" + g.Key)} ({g.Count()})")).ToArray();
                if (details.Length > 0) panel.Children.Add(new ScrollViewer
                {
                    MaxHeight = 260, Content = new TextBlock { TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true, Text = string.Join("\n\n", details) }
                });
                var preview = new ContentDialog
                {
                    XamlRoot = root, Title = Text("Preview"), Content = panel,
                    CloseButtonText = Text("Cancel"), DefaultButton = ContentDialogButton.Close,
                    PrimaryButtonText = plan.CanApply ? Text("Apply") : ""
                };
                if (await preview.ShowAsync() != ContentDialogResult.Primary || !plan.CanApply) return;
                await window.RunImportAsync(async progress =>
                {
                    progress.Report(90);
                    await Task.Run(async () =>
                    {
                        using var scope = services.CreateScope();
                        await plan.ApplyAsync(scope.ServiceProvider.GetRequiredService<ShesDbContext>());
                    });
                    return new KnxImportResult();
                });
                ShowImportMessage(InfoBarSeverity.Informational, Text("Done"));
            }
            catch (EtsImportException ex)
            {
                ShowImportMessage(InfoBarSeverity.Error, _resourceLoader.GetString("KnxImport_" + ex.Error));
            }
            catch (Exception)
            {
                ShowImportMessage(InfoBarSeverity.Error, Text("Failed"));
            }
        }

        private async Task ImportKnxProject()
        {
            if (KnxProject is null) return;
            var options = new KnxImportOptions { ProjectNumber = ImportNumber.Trim() };

            if (App.MainWindow is not MainView window) return;
            using var scope = App.Services.CreateScope();
            var importer = scope.ServiceProvider.GetRequiredService<IKnxImportService>();
            var result = await window.RunImportAsync(progress =>
                importer.ImportProjectAsync(KnxProject.Path, options, KnxProjectPassword, progress));

            if (result.Successful)
            {
                projects.Add(result.Data.Project);
                RefreshProjects();
                SelectedProject = result.Data.Project;
                OpenProject();
                var summary = result.Data.Warnings.GroupBy(w => w.Code)
                    .Select(group => $"{_resourceLoader.GetString("KnxImport_" + group.Key)} ({group.Count()})").ToList();
                if (summary.Count > 0) ShowImportMessage(InfoBarSeverity.Warning,
                    string.Join(", ", summary));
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
