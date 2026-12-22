using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace KnxHelden.SHES.App.Views
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class StructureView : Page
    {
        public StructureViewModel ViewModel { get; }

        public StructureView()
        {
            ViewModel = App.Services.GetRequiredService<StructureViewModel>();
            this.InitializeComponent();
            ViewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(StructureViewModel.Selection))
                    UpdateTabs();
            };
            UpdateTabs();
        }

        private readonly ResourceLoader resources = App.Services.GetRequiredService<ResourceLoader>();

        private string Label(StandardFunctionType type) => resources.GetString("Function_" + type);

        private void FunctionContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (sender is TextBlock block && args.NewValue is StructureFunction item)
                block.Text = Label(item.StandardType);
        }

        private async void AddFunction(object sender, RoutedEventArgs args) => await ShowFunctionAsync(null);

        private async void EditFunction(object sender, ItemClickEventArgs args) =>
            await ShowFunctionAsync((StructureFunction)args.ClickedItem);

        private async Task ShowFunctionAsync(StructureFunction? function)
        {
            var types = Enum.GetValues<StandardFunctionType>();
            var sites = ViewModel.Installations;
            var site = new ComboBox
            {
                Header = resources.GetString("Function_Installation"),
                ItemsSource = sites.Select(i => i.Name).ToArray(),
                SelectedIndex = 0,
                Visibility = function == null && sites.Count > 1 ? Visibility.Visible : Visibility.Collapsed
            };
            var name = new TextBox { Header = resources.GetString("Function_Name"), Text = function?.Name ?? "" };
            var type = new ComboBox
            {
                Header = resources.GetString("Function_Type"),
                ItemsSource = types.Select(Label).ToArray(),
                SelectedIndex = Array.IndexOf(types, function?.StandardType ?? StandardFunctionType.Custom),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = resources.GetString(function == null ? "Function_Add/Content" : "Function_Edit"),
                PrimaryButtonText = resources.GetString("Function_Save"),
                CloseButtonText = resources.GetString("Function_Cancel"),
                Content = new StackPanel { Spacing = 12, Children = { name, site, type, error } },
                IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text)
            };
            name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                var deferral = args.GetDeferral();
                try
                {
                    await ViewModel.SaveAsync(function?.InstallationId ?? sites[site.SelectedIndex].Id,
                        function?.Id, name.Text, types[type.SelectedIndex]);
                }
                catch (Exception)
                {
                    args.Cancel = true;
                    error.Text = resources.GetString("Function_Error");
                    error.Visibility = Visibility.Visible;
                }
                finally { deferral.Complete(); }
            };
            await dialog.ShowAsync();
        }

        private void UpdateTabs()
        {
            var selection = ViewModel.Selection;
            var selected = Tabs.SelectedItem;
            FunctionsTab.Visibility = selection.IsContainer ? Visibility.Visible : Visibility.Collapsed;
            var hasDevices = selection.Devices.Count > 0;
            DevicesTab.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;
            CabinetTab.Visibility = selection.ShowCabinet ? Visibility.Visible : Visibility.Collapsed;
            Tabs.Visibility = selection.IsContainer ? Visibility.Visible : Visibility.Collapsed;
            if (!selection.IsContainer)
                Tabs.SelectedItem = null;
            else if (selected is TabViewItem tab && tab.Visibility == Visibility.Visible)
                Tabs.SelectedItem = tab;
            else
                Tabs.SelectedItem = hasDevices ? DevicesTab : selection.ShowCabinet ? CabinetTab : FunctionsTab;
        }
    }
}
