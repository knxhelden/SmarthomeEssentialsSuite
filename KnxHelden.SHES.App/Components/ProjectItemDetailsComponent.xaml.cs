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
