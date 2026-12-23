using KnxHelden.SHES.App.ComponentModels;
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

    private bool refreshingTypes;

    private void RefreshTypes()
    {
        refreshingTypes = true;
        TypeError.IsOpen = false;
        try
        {
            ItemType.ItemsSource = null;
            if (ViewModel.Editor is not { } editor) return;
            var options = ViewModel.GetTypes(editor.Item);
            ItemType.ItemsSource = options;
            ItemType.SelectedIndex = 0;
            ItemType.IsEnabled = options.Count > 1;
            SourceLabel.Text = ViewModel.TypeSourceLabel;
            ConfidenceLabel.Text = ViewModel.TypeConfidenceLabel;
            ConfirmType.IsEnabled = ViewModel.CanConfirmType;
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            TypeError.IsOpen = true;
        }
        finally { refreshingTypes = false; }
    }

    private void TypeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ItemType.SelectedIndex > 0) SaveType();
    }

    private void ConfirmDeviceType(object sender, RoutedEventArgs args)
    {
        if (ViewModel.CanConfirmType) SaveType();
    }

    private async void SaveType()
    {
        if (refreshingTypes || !ItemType.IsEnabled ||
            ItemType.SelectedItem is not ProjectItemDetailsComponentModel.TypeOption option ||
            ViewModel.Editor is not { } editor) return;

        ItemType.IsEnabled = false;
        ConfirmType.IsEnabled = false;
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
