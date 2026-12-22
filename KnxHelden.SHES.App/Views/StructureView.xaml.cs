using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Linq;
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
            FunctionName.Header = resources.GetString("Function_Name");
            FunctionType.Header = resources.GetString("Function_Type");
            FunctionType.ItemsSource = types.Select(Label).ToArray();
            SaveFunctionButton.Content = resources.GetString("Function_Save");
            FunctionError.Text = resources.GetString("Function_Error");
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

        private readonly StandardFunctionType[] types = Enum.GetValues<StandardFunctionType>();
        private StructureFunction? currentFunction;

        private void EditFunction(object sender, ItemClickEventArgs args)
        {
            if (args.ClickedItem is not StructureFunction function || function.Id == currentFunction?.Id)
                return;
            var tree = ProjectTreeCompoment.ViewModel;
            if (tree.SelectedNode is StructureFunction && ViewModel.Selection.Location is { } location)
                tree.SelectedNode = location.TreeChildren.OfType<StructureFunction>().Single(f => f.Id == function.Id);
            else
                ShowFunction(function);
        }

        private void ShowFunction(StructureFunction? function)
        {
            currentFunction = function;
            ItemDetails.Visibility = function == null ? Visibility.Visible : Visibility.Collapsed;
            FunctionDetails.Visibility = function == null ? Visibility.Collapsed : Visibility.Visible;
            FunctionList.SelectedItem = function;
            if (function == null) return;

            FunctionDetails.SelectedIndex = 0;
            FunctionName.Text = function.Name;
            FunctionDescription.Text = function.Description ?? string.Empty;
            FunctionType.SelectedIndex = Array.IndexOf(types, function.StandardType);
            FunctionError.Visibility = Visibility.Collapsed;
        }

        private void ValidateFunction(object sender, RoutedEventArgs args)
        {
            if (SaveFunctionButton != null)
                SaveFunctionButton.IsEnabled = !string.IsNullOrWhiteSpace(FunctionName.Text)
                    && FunctionType.SelectedIndex >= 0;
        }

        private async void SaveFunction(object sender, RoutedEventArgs args)
        {
            if (currentFunction is not { } function || ViewModel.Selection.Location is not { } location)
                return;
            var tree = ProjectTreeCompoment.ViewModel;
            var treeFunction = tree.SelectedNode as StructureFunction;
            ProjectTreeCompoment.IsEnabled = false;
            FunctionDetails.IsEnabled = false;
            FunctionList.IsEnabled = false;
            FunctionError.Visibility = Visibility.Collapsed;
            try
            {
                await ViewModel.SaveAsync(function, FunctionName.Text, types[FunctionType.SelectedIndex],
                    FunctionDescription.Text);
                if (treeFunction != null && (tree.SelectedNode == null || ReferenceEquals(tree.SelectedNode, treeFunction)))
                    tree.SelectedNode = location.TreeChildren.OfType<StructureFunction>()
                        .FirstOrDefault(f => f.Id == treeFunction.Id);
                if (ViewModel.Selection.Location == location)
                    ShowFunction(ViewModel.Selection.Functions.FirstOrDefault(f => f.Id == function.Id));
            }
            catch (Exception)
            {
                if (currentFunction == function)
                    FunctionError.Visibility = Visibility.Visible;
            }
            finally
            {
                ProjectTreeCompoment.IsEnabled = true;
                FunctionDetails.IsEnabled = true;
                FunctionList.IsEnabled = true;
            }
        }

        private void UpdateTabs()
        {
            var selection = ViewModel.Selection;
            var node = ProjectTreeCompoment.ViewModel.SelectedNode as StructureFunction;
            ShowFunction(selection.Functions.FirstOrDefault(f => f.Id == node?.Id));
            var selected = Tabs.SelectedItem;
            FunctionsTab.Visibility = selection.IsContainer ? Visibility.Visible : Visibility.Collapsed;
            var hasDevices = selection.Devices.Count > 0;
            DevicesTab.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;
            CabinetTab.Visibility = selection.ShowCabinet ? Visibility.Visible : Visibility.Collapsed;
            Tabs.Visibility = selection.IsContainer ? Visibility.Visible : Visibility.Collapsed;
            if (!selection.IsContainer)
                Tabs.SelectedItem = null;
            else if (currentFunction != null)
                Tabs.SelectedItem = FunctionsTab;
            else if (selected is TabViewItem tab && tab.Visibility == Visibility.Visible)
                Tabs.SelectedItem = tab;
            else
                Tabs.SelectedItem = hasDevices ? DevicesTab : selection.ShowCabinet ? CabinetTab : FunctionsTab;
        }
    }
}
