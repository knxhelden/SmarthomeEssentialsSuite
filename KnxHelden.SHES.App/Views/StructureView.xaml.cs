using KnxHelden.SHES.App.ComponentModels;
using System.Collections.Generic;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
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
            FunctionError.Text = resources.GetString("Function_Error");
            ViewModel.PropertyChanged += (_, args) =>
            {
                if (!refreshing && args.PropertyName == nameof(StructureViewModel.Selection))
                    UpdateTabs();
            };
            UpdateTabs();
        }

        private readonly ResourceLoader resources = App.Services.GetRequiredService<ResourceLoader>();

        private bool CanPrepare(bool canAssign, bool loading, IStructureNode? selectedNode) =>
            canAssign && !loading && selectedNode is ObservableProjectItem;

        private async void OpenDeviceTypePreparation(object sender, RoutedEventArgs args)
        {
            var tree = ProjectTreeCompoment.ViewModel;
            if (!CanPrepare(ViewModel.CanAssignDeviceTypes, tree.IsTreeLoading, tree.SelectedNode) ||
                ViewModel.PrepareDeviceTypes() is not { } preparation ||
                tree.CurrentProject?.Id != preparation.ProjectId) return;

            var dialog = new DeviceMappingDialog(preparation) { XamlRoot = XamlRoot };
            await dialog.OpenAsync();
            if (ItemDetails.ViewModel.Editor is { ShowPhysicalAddress: true } editor)
                ItemDetails.ViewModel.Select(editor.Item);
        }

        private string Label(StandardFunctionType type) => resources.GetString("Function_" + type);

        private void FunctionContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            if (sender is TextBlock block && args.NewValue is StructureFunction item)
                block.Text = Label(item.StandardType);
        }

        private readonly StandardFunctionType[] types = Enum.GetValues<StandardFunctionType>();
        private FunctionEditor? editor;

        private void EditDevice(object sender, ItemClickEventArgs args)
        {
            if (args.ClickedItem is not StructureDevice row) return;
            if (ProjectTreeCompoment.ViewModel.SelectedNode is StructureFunction)
                ProjectTreeCompoment.ViewModel.SelectedNode = ViewModel.Selection.Location;
            ShowFunction(null);
            ItemDetails.ViewModel.Select(row.Item);
        }

        private void EditFunction(object sender, ItemClickEventArgs args)
        {
            if (args.ClickedItem is not StructureFunction function || function.Id == editor?.Value.Id)
                return;
            var tree = ProjectTreeCompoment.ViewModel;
            if (tree.SelectedNode is StructureFunction && ViewModel.Selection.Location is { } location)
                tree.SelectedNode = location.TreeChildren.OfType<StructureFunction>().Single(f => f.Id == function.Id);
            else
                ShowFunction(function);
        }

        private ObservableProjectItem? currentLocation;
        private bool refreshing;
        private readonly Dictionary<Guid, FunctionEditor> drafts = new();

        private void ShowFunction(StructureFunction? function)
        {
            // The tree can change selection before the old text box loses focus.
            CommitFunction(this, null);
            editor = null;
            currentLocation = ViewModel.Selection.Location;
            ItemDetails.Visibility = function == null ? Visibility.Visible : Visibility.Collapsed;
            FunctionDetails.Visibility = function == null ? Visibility.Collapsed : Visibility.Visible;
            FunctionList.SelectedItem = function;
            if (function == null) return;

            Devices.ClearSelection();
            ItemDetails.ViewModel.Select(currentLocation);
            var location = currentLocation!;
            var next = drafts.TryGetValue(function.Id, out var draft) ? draft :
                new FunctionEditor(function, edit => ViewModel.SaveAsync(location, edit));
            var value = next.Value;
            FunctionDetails.SelectedIndex = 0;
            FunctionName.Text = value.Name;
            FunctionDescription.Text = value.Description ?? string.Empty;
            FunctionType.SelectedIndex = Array.IndexOf(types, value.StandardType);
            FunctionError.Visibility = Visibility.Collapsed;
            editor = next;
            if (next.SaveFailed) ShowSaveError();
        }

        private void FunctionKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            if (sender is TextBox { AcceptsReturn: true } &&
                InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down))
                return;

            e.Handled = true;
            CommitFunction(sender, e);
        }

        private async void CommitFunction(object sender, RoutedEventArgs? args)
        {
            if (editor is not { } active || currentLocation is not { } location ||
                FunctionType.SelectedIndex < 0) return;

            if (string.IsNullOrWhiteSpace(FunctionName.Text))
            {
                FunctionError.Text = resources.GetString("StructureView_InvalidName/Message");
                FunctionError.Visibility = Visibility.Visible;
                return;
            }

            FunctionError.Visibility = Visibility.Collapsed;
            var id = active.Value.Id;
            var commit = active.CommitAsync(FunctionName.Text, FunctionDescription.Text,
                types[FunctionType.SelectedIndex]);
            if (!commit.IsCompleted || active.SaveFailed) drafts[id] = active;
            if (await commit)
            {
                drafts.Remove(id);
                RefreshFunctions(location);
            }
            else if (active.SaveFailed && editor == active)
                ShowSaveError();
        }

        private void ShowSaveError()
        {
            FunctionError.Text = resources.GetString("Function_Error");
            FunctionError.Visibility = Visibility.Visible;
        }
        private void RefreshFunctions(ObservableProjectItem location)
        {
            // Rebuilding the tree replaces its function nodes. Keep the active editor intact.
            var tree = ProjectTreeCompoment.ViewModel;
            var sameLocation = ViewModel.Selection.Location == location;
            var selected = tree.SelectedNode as StructureFunction;
            refreshing = true;
            try
            {
                ViewModel.RefreshFunctions(location);
                if (!sameLocation) return;
                if (selected != null)
                    tree.SelectedNode = location.TreeChildren.OfType<StructureFunction>()
                        .FirstOrDefault(f => f.Id == selected.Id);
                FunctionList.SelectedItem = ViewModel.Selection.Functions.FirstOrDefault(f => f.Id == editor?.Value.Id);
            }
            finally
            {
                refreshing = false;
            }
        }
        private void UpdateTabs()
        {
            var selection = ViewModel.Selection;
            var node = ProjectTreeCompoment.ViewModel.SelectedNode as StructureFunction;
            ShowFunction(selection.Functions.FirstOrDefault(f => f.Id == node?.Id));
            // A function uses its parent location for editing, but has no tabs of its own.
            if (node != null || !selection.IsContainer)
            {
                Tabs.Visibility = Visibility.Collapsed;
                Tabs.SelectedItem = null;
                return;
            }

            var selected = Tabs.SelectedItem;
            FunctionsTab.Visibility = Visibility.Visible;
            var hasDevices = selection.Devices.Count > 0;
            DevicesTab.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;
            CabinetTab.Visibility = selection.ShowCabinet ? Visibility.Visible : Visibility.Collapsed;
            Tabs.Visibility = Visibility.Visible;
            if (selected is TabViewItem tab && tab.Visibility == Visibility.Visible)
                Tabs.SelectedItem = tab;
            else
                Tabs.SelectedItem = hasDevices ? DevicesTab : selection.ShowCabinet ? CabinetTab : FunctionsTab;
        }
    }
}
