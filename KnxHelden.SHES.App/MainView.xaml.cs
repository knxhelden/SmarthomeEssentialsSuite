using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.App.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using KnxHelden.SHES.Services.Knx;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace KnxHelden.SHES.App
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainView : Window
    {
        private ResourceLoader _resourceLoader;

        public MainViewModel ViewModel { get; }

        public MainView()
        {
            ViewModel = App.Services.GetRequiredService<MainViewModel>();
            _resourceLoader = App.Services.GetRequiredService<ResourceLoader>();
            this.InitializeComponent();
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = 900;
                presenter.PreferredMinimumHeight = 620;
            }

            AppWindow.Closing += (_, args) =>
            {
                if (ImportOverlay.Visibility == Visibility.Visible) args.Cancel = true;
            };

            ViewModel.ProjectOpened += (_, _) => AppNavigation.SelectedItem = StructureNavigation;
            AppNavigation.SelectedItem = ProjectsNavigation;
            UpdateProjectLabels();
        }

        internal void RefreshLanguage()
        {
            _resourceLoader = App.Services.GetRequiredService<ResourceLoader>();
            Title = _resourceLoader.GetString("AppDisplayName");
            ProjectsNavigation.Content = _resourceLoader.GetString("AppNavigation_Projects/Content");
            StructureNavigation.Content = _resourceLoader.GetString("AppNavigation_Structure/Content");
            KnxNavigation.Content = _resourceLoader.GetString("AppNavigation_Knx/Content");
            MasterDataNavigation.Content = _resourceLoader.GetString("AppNavigation_MasterData/Content");
            PageTitle.Text = _resourceLoader.GetString("AppNavigation_Settings");
            if (AppNavigation.SettingsItem is NavigationViewItem settings)
            {
                settings.Content = PageTitle.Text;
                AutomationProperties.SetName(settings, PageTitle.Text);
                ToolTipService.SetToolTip(settings, PageTitle.Text);
            }
            UpdateProjectLabels();
            ContentFrame.Navigate(typeof(SettingsView));
        }

        private void UpdateProjectLabels()
        {
            var close = _resourceLoader.GetString("ActiveProject_Close");
            ToolTipService.SetToolTip(CloseProjectButton, close);
            AutomationProperties.SetName(CloseProjectButton, close);
            AutomationProperties.SetName(ProjectDetails, _resourceLoader.GetString("ActiveProject_Edit"));
        }

        private bool editingProject;

        private Visibility ProjectVisibility(bool active) =>
            active ? Visibility.Visible : Visibility.Collapsed;

        internal async Task EditProjectAsync(ObservableProject project)
        {
            if (editingProject || !AppNavigation.IsEnabled) return;
            editingProject = true;
            try
            {
                var dialog = new ProjectEditDialog { XamlRoot = AppNavigation.XamlRoot };
                await dialog.EditAsync(project);
            }
            finally { editingProject = false; }
        }

        private async void EditCurrentProject(object sender, RoutedEventArgs e)
        {
            if (ViewModel.CurrentProject is { } project) await EditProjectAsync(project);
        }

        private void CloseShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (!ViewModel.IsCurrentProject) return;
            args.Handled = true;
            CloseActiveProject();
        }

        private void CloseProject(object sender, RoutedEventArgs e) => CloseActiveProject();

        private void CloseActiveProject()
        {
            if (!ViewModel.IsCurrentProject || !AppNavigation.IsEnabled || editingProject) return;
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(AppNavigation.XamlRoot))
                if (popup.IsOpen && popup.Child is not ToolTip) return;

            AppNavigation.SelectedItem = ProjectsNavigation;
            ViewModel.CloseProject();
        }

        internal async Task<KnxImportResult> RunImportAsync(Func<IProgress<int>, Task<KnxImportResult>> import, bool finish = true)
        {
            void Display(int value)
            {
                ImportRing.Value = value;
                Percent.Text = $"{value} %";
                Phase.Text = _resourceLoader.GetString(value switch
                {
                    < 60 => "Import_Reading",
                    < 75 => "Import_Resolving",
                    < 90 => "Import_Analyzing",
                    < 100 => "Import_Saving",
                    _ => "Import_Done"
                });
            }

            AppNavigation.IsEnabled = false;
            ImportOverlay.Visibility = Visibility.Visible;
            try
            {
                Display(0);
                var progress = new Progress<int>(value =>
                {
                    if (value > ImportRing.Value) Display(value);
                });
                var result = await import(progress);
                if (result.Successful && finish)
                {
                    Display(100);
                    await Task.Delay(400);
                }
                return result;
            }
            finally
            {
                ImportOverlay.Visibility = Visibility.Collapsed;
                AppNavigation.IsEnabled = true;
            }
        }

        private void AppNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            Type? pageType = null;

            if (args.IsSettingsSelected) // Special handling for settings
            {
                pageType = typeof(SettingsView);
                PageTitle.Text = _resourceLoader.GetString("AppNavigation_Settings");
            }
            else if (args.SelectedItem is NavigationViewItem selectedItem)
            {
                string? pageName = selectedItem.Tag?.ToString();
                PageTitle.Text = selectedItem.Content?.ToString() ?? "";

                pageType = pageName switch
                {
                    nameof(ProjectsView) => typeof(ProjectsView),
                    nameof(KnxView) => typeof(KnxView),
                    nameof(StructureView) => typeof(StructureView),
                    nameof(MasterDataView) => typeof(MasterDataView),
                    _ => null
                };
            }

            if (pageType != null)
            {
                if (pageType == typeof(KnxView)) ContentFrame.Navigate(pageType, ViewModel.CurrentProject?.Id.ToString());
                else ContentFrame.Navigate(pageType);
            }
        }
    }
}
