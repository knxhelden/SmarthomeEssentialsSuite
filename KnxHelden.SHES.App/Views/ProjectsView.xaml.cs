using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.EntityFrameworkCore;
using KnxHelden.SHES.Data;
using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace KnxHelden.SHES.App.Views;

public sealed partial class ProjectsView : Page
{
    public ProjectsViewModel ViewModel { get; }

    public ProjectsView()
    {
        ViewModel = App.Services.GetRequiredService<ProjectsViewModel>();
        InitializeComponent();
    }

    private Grid? hoveredTile;
    private Grid? menuTile;

    private void TileEntered(object sender, PointerRoutedEventArgs e)
    {
        hoveredTile = (Grid)sender;
        UpdateActions(hoveredTile);
    }

    private void TileExited(object sender, PointerRoutedEventArgs e)
    {
        var tile = (Grid)sender;
        if (hoveredTile == tile) hoveredTile = null;
        UpdateActions(tile);
    }

    private void TileFocusChanged(object sender, RoutedEventArgs e) => UpdateActions((Grid)sender);

    private void ActionsOpened(object sender, object e)
    {
        if (((MenuFlyout)sender).Target is Button { Parent: StackPanel { Parent: Grid tile } })
        {
            menuTile = tile;
            UpdateActions(tile);
        }
    }

    private void ActionsClosed(object sender, object e)
    {
        var tile = menuTile;
        menuTile = null;
        if (tile != null) UpdateActions(tile);
    }

    private void UpdateActions(Grid tile)
    {
        var actions = (StackPanel)tile.FindName("Actions");
        var visible = tile == hoveredTile || tile == menuTile ||
            actions.Children.OfType<Button>().Any(button => button.FocusState != FocusState.Unfocused);
        actions.Opacity = visible ? 1 : 0;
    }

    private void IgnoreActionsDoubleTap(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;

    private void OpenTile(object sender, DoubleTappedRoutedEventArgs e)
    {
        e.Handled = true;
        OpenProject(sender, e);
    }

    private void OpenProject(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ObservableProject project }) return;
        ViewModel.SelectedProject = project;
        ViewModel.OpenProjectCommand.Execute(null);
    }

    private async void DeleteProject(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ObservableProject project }) return;
        ViewModel.SelectedProject = project;
        await ViewModel.DeleteProjectCommand.ExecuteAsync(DeleteDialog);
    }

    private async void Reimport(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: ObservableProject project })
            await ViewModel.ImportKnxProjectDialog(ImportKnxProjectDialog, project);
    }

    private async void History(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: ObservableProject project }) return;
        var resources = App.Services.GetRequiredService<ResourceLoader>();
        using var scope = App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShesDbContext>();
        var rows = await db.KnxImportRuns.AsNoTracking().Where(r => r.ProjectId == project.Id)
            .OrderByDescending(r => r.Revision)
            .Select(r => new { r.Revision, r.ImportedUtc, r.SourceName, r.SourceId, r.SchemaVersion,
                r.Summary, r.WarningCount, r.FileHash }).ToListAsync();
        if (!IsLoaded) return;
        var details = rows.Select(r => $"#{r.Revision} · {r.ImportedUtc.ToLocalTime():g} · {r.SourceName}\n{r.SourceId} · ETS XML {r.SchemaVersion} · {resources.GetString("Revision_Warnings")} {r.WarningCount}\n{r.Summary}\nSHA-256 {r.FileHash}").ToArray();
        await new ContentDialog
        {
            XamlRoot = XamlRoot, Title = project.Name, CloseButtonText = resources.GetString("Revision_Close"),
            Content = new ScrollViewer { MaxHeight = 440, Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                Text = rows.Count == 0 ? resources.GetString("Revision_Empty") : string.Join("\n\n", details)
            } }
        }.ShowAsync();
    }

    private async void EditProject(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ObservableProject project } && App.MainWindow is MainView window)
        {
            await window.EditProjectAsync(project);
            ViewModel.RefreshProjects();
        }
    }
}
