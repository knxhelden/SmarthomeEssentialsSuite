using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Models.Enumerations;
using System.Linq;
using System;
using System.Collections.Generic;
using KnxHelden.SHES.Models.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace KnxHelden.SHES.App.Components;

public sealed partial class ProjectItemDetailsComponent : UserControl
{
    public ProjectItemDetailsComponentModel ViewModel { get; }

    public ProjectItemDetailsComponent()
    {
        ViewModel = App.Services.GetRequiredService<ProjectItemDetailsComponentModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ViewModel.Editor)) RefreshTypes();
        };
        RefreshTypes();
    }

    private IReadOnlyList<Manufacturer> manufacturers = [];
    private bool refreshingTypes;

    private string ManufacturerName => ViewModel.Editor?.Manufacturer is { } name && name != "–" ? name : string.Empty;

    private void OpenManufacturers(object sender, RoutedEventArgs args)
    {
        if (refreshingTypes || ManufacturerInput.IsSuggestionListOpen) return;
        manufacturers = [];
        ManufacturerInput.ItemsSource = null;
        try
        {
            manufacturers = ViewModel.GetManufacturers();
            ManufacturerInput.ItemsSource = manufacturers;
            ManufacturerInput.IsSuggestionListOpen = manufacturers.Count > 0;
        }
        catch (Exception ex) { ProductSaveFailed(ex); }
    }

    private void FilterManufacturers(AutoSuggestBox box, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (refreshingTypes || args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || !args.CheckCurrent()) return;
        var query = box.Text.Trim();
        bool Matches(string name) => name.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        var matches = manufacturers.Where(m => Matches(m.Name) || m.Aliases.Any(Matches)).ToArray();
        box.ItemsSource = matches;
        box.IsSuggestionListOpen = matches.Length > 0;
    }

    // Arrow keys only preview a suggestion. Click or Enter confirms it.
    private void SubmitManufacturer(AutoSuggestBox box, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var manufacturer = args.ChosenSuggestion as Manufacturer ??
            new ManufacturerDirectory(manufacturers).Find(args.QueryText);
        if (manufacturer != null) AssignManufacturer(manufacturer);
        else box.Text = ManufacturerName;
    }

    private void AssignManufacturer(Manufacturer manufacturer)
    {
        try
        {
            ViewModel.ChangeManufacturer(manufacturer);
            ManufacturerError.IsOpen = false;
        }
        catch (Exception ex) { ProductSaveFailed(ex); }
        ManufacturerInput.Text = ManufacturerName;
    }

    private void RestoreManufacturer(object sender, RoutedEventArgs args)
    {
        ManufacturerInput.Text = ManufacturerName;
    }

    private void OrderNumberChanging(TextBox box, TextBoxTextChangingEventArgs args)
    {
        if (refreshingTypes || ViewModel.Editor is not { } editor) return;
        try
        {
            ViewModel.ChangeOrderNumber(box.Text);
            ManufacturerError.IsOpen = false;
        }
        catch (Exception ex)
        {
            ProductSaveFailed(ex);
            refreshingTypes = true;
            try { box.Text = editor.OrderNumber == "–" ? "" : editor.OrderNumber; }
            finally { refreshingTypes = false; }
        }
    }

    private void ProductSaveFailed(Exception ex)
    {
        System.Diagnostics.Debug.WriteLine(ex);
        ManufacturerError.IsOpen = true;
    }

    private void RefreshTypes()
    {
        refreshingTypes = true;
        TypeError.IsOpen = false;
        ManufacturerError.IsOpen = false;
        ManufacturerInput.IsSuggestionListOpen = false;
        ManufacturerInput.Text = ManufacturerName;
        OrderNumberInput.Text = ViewModel.Editor?.OrderNumber is { } number && number != "–" ? number : string.Empty;
        try
        {
            ItemType.ItemsSource = null;
            ItemBusType.ItemsSource = null;
            ItemBusType.Visibility = Visibility.Collapsed;
            if (ViewModel.Editor is not { } editor) return;
            ItemType.Header = ViewModel.GetTypeHeader(editor.Item);
            var options = ViewModel.GetTypes(editor.Item);
            ItemType.ItemsSource = options;
            ItemType.IsEnabled = options.Count > 1;
            if (editor.Item.DeviceDetails is { } device)
            {
                ItemType.SelectedItem = options.FirstOrDefault(o => Equals(o.Value, device.Type));
                var buses = ViewModel.GetBusTypes();
                ItemBusType.ItemsSource = buses;
                ItemBusType.SelectedItem = buses.FirstOrDefault(o => Equals(o.Value, device.BusType));
                ItemBusType.IsEnabled = true;
                ItemBusType.Visibility = Visibility.Visible;
                PhysicalAddress.IsEnabled = device.BusType == BusType.Knx;
            }
            else ItemType.SelectedIndex = 0;
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            TypeError.IsOpen = true;
        }
        finally { refreshingTypes = false; }
    }

    private async void TypeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (refreshingTypes || sender is not ComboBox combo || !combo.IsEnabled ||
            combo.SelectedItem is not ProjectItemDetailsComponentModel.TypeOption option ||
            ViewModel.Editor is not { } editor) return;

        ItemType.IsEnabled = false;
        ItemBusType.IsEnabled = false;
        try
        {
            await editor.CommitAsync();
            if (ViewModel.Editor != editor) return;
            if (editor.HasChanges) RefreshTypes();
            else ViewModel.ChangeType(editor.Item, option);
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (ViewModel.Editor != editor) return;
            RefreshTypes();
            TypeError.IsOpen = true;
        }
    }

    private async void Commit(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Editor is { } editor) await editor.CommitAsync();
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if (sender is TextBox { AcceptsReturn: true } &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down))
            return;

        e.Handled = true;
        Commit(sender, e);
    }
}
