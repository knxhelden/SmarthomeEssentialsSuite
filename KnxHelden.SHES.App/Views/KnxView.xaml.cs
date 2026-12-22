using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.Views;

public sealed partial class KnxView : Page
{
    private readonly Stack<(ExplorerItem Item, string Query, string? Kind, int Status)> history = new();
    private CancellationTokenSource? loading;
    private KnxExplorer explorer = new();
    private ExplorerSection section;
    private bool updating;
    private readonly ResourceLoader resources = App.Services.GetRequiredService<ResourceLoader>();
    private string Label(string key) => resources.GetString("Explorer_" + key);
    private string? Kind => Filter.SelectedIndex > 0 ? Filter.SelectedItem as string : null;

    public KnxView()
    {
        InitializeComponent();
        NewFunction.Content = Label("NewFunction");
        EditFunction.Content = Label("EditFunction");
        Query.PlaceholderText = Label("Search");
        BackLabel.Text = Label("Back");
        StatusFilter.ItemsSource = Enum.GetNames<FunctionStatus>().Select(Label).Prepend(Label("AllStates")).ToArray();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StatusFilter, Label("Status"));
        NoMatches.Text = Label("NoMatches");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Filter, Label("Filter"));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        loading?.Cancel();
        base.OnNavigatedFrom(e);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await LoadProjectAsync(Guid.Parse((string)e.Parameter));
    }

    private async Task LoadProjectAsync(Guid id, Guid? selected = null)
    {
        Busy.IsActive = true;
        Tools.Visibility = Browser.Visibility = NewFunction.Visibility = Visibility.Collapsed;
        Tiles.Children.Clear();
        history.Clear();
        using var request = new CancellationTokenSource();
        loading = request;
        var token = request.Token;
        try
        {

            var labels = Enum.GetNames<ExplorerSection>().Concat(Enum.GetNames<KnxFunctionKind>())
                .Concat(Enum.GetNames<KnxSignalRole>())
                .Concat(Enum.GetNames<KnxFindingKind>().Select(k => "Hint" + k))
                .Concat("Installation Area Line Segment Range Address Device Channel Object Communication Read Write Transmit Update Init Sending Receiving Review".Split(' '))
                .Distinct().ToDictionary(k => k, Label);
            foreach (var key in Enum.GetNames<KnxFindingKind>())
                labels[key] = resources.GetString("KnxAnalysis_" + key);
            foreach (var key in Enum.GetNames<FunctionStatus>().Concat(
                "Ready Target Listen IssueLocation IssueName IssuePort IssueDuplicate IssueLink IssueTarget IssueType IssueDirection IssueRead IssueRequired".Split(' ')))
                labels[key] = Label(key);
            var services = App.Services;
            var result = await Task.Run(async () =>
            {
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ShesDbContext>();
                return await KnxExplorer.LoadAsync(db, id, key => labels[key], token);
            }, token);
            token.ThrowIfCancellationRequested();
            explorer = result;
            if (explorer.Functions.Sites.Count == 0)
            {
                Overview.Text = Label("Empty");
                return;
            }
            int Total(string kind) => explorer.Items.Count(x => x.Kind == labels[kind]);
            Overview.Text = string.Format(Label("Summary"), Total("Area"), Total("Line"), Total("Device"),
                Total("Address"), explorer.SignalCount);
            foreach (var tab in Enum.GetValues<ExplorerSection>())
            {
                var count = explorer.Items.Count(i => i.Section == tab);
                var button = new ToggleButton
                {
                    Tag = tab.ToString(), HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 8, 12, 8),
                    Content = new TextBlock
                    {
                        Text = $"{labels[tab.ToString()]}  ·  {count}", TextWrapping = TextWrapping.Wrap
                    }
                };
                Grid.SetColumn(button, Tiles.Children.Count % 3);
                Grid.SetRow(button, Tiles.Children.Count / 3);
                button.Click += (_, _) => Open(tab);
                Tiles.Children.Add(button);
            }
            Browser.Visibility = Tools.Visibility = Visibility.Visible;
            NewFunction.Visibility = Visibility.Visible;
            if (selected.HasValue)
                Open(ExplorerSection.Suggestions, explorer.Items.FirstOrDefault(x => x.Function?.Id == selected));
            else Open(ExplorerSection.Topology);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ILogger<KnxView>>().LogError("KNX view failed ({Type})", ex.GetType().Name);
            Overview.Text = Label("Error");
        }
        finally
        {
            loading = null;
            Busy.IsActive = false;
        }
    }

    private void Open(ExplorerSection tab, ExplorerItem? target = null, string query = "", string? kind = null, int status = 0)
    {
        updating = true;
        section = tab;
        StatusFilter.Visibility = tab == ExplorerSection.Suggestions ? Visibility.Visible : Visibility.Collapsed;
        StatusFilter.SelectedIndex = status;
        if (target == null) history.Clear();
        Back.IsEnabled = history.Count > 0;
        foreach (var tile in Tiles.Children.OfType<ToggleButton>())
            tile.IsChecked = (string)tile.Tag == tab.ToString();
        Query.Text = query;
        var kinds = explorer.Search(section, "").Select(x => x.Kind).Distinct().Order().ToList();
        kinds.Insert(0, Label("All"));
        Filter.ItemsSource = kinds;
        Filter.SelectedIndex = kind == null ? 0 : kinds.IndexOf(kind);
        updating = false;
        Refresh(target);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Refresh();
    private void FilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void Refresh(ExplorerItem? target = null)
    {
        if (updating || Filter == null || Results == null) return;
        var matches = explorer.Search(section, Query.Text, Kind)
            .Where(x => x.Function == null || StatusFilter.SelectedIndex <= 0 ||
                (int)x.Function.Status == StatusFilter.SelectedIndex - 1).ToList();
        CountLabel.Text = matches.Count.ToString();
        Results.ItemsSource = matches;
        NoMatches.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.SelectedItem = target ?? matches.FirstOrDefault();
        if (Results.SelectedItem != null) Results.ScrollIntoView(Results.SelectedItem);
    }

    private void SelectItem(object sender, SelectionChangedEventArgs e)
    {
        var item = Results.SelectedItem as ExplorerItem;
        EditFunction.Visibility = item?.Function == null ? Visibility.Collapsed : Visibility.Visible;
        Category.Text = item?.Kind ?? "";
        Heading.Text = item?.Title ?? "";
        Description.Text = item?.Details ?? "";
        Related.Text = item?.Links.Count > 0 ? $"{Label("Links")} ({item.Links.Count})" : "";
        References.ItemsSource = item?.Links;
        DetailsScroll.ChangeView(null, 0, null, true);
    }

    private void Follow(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ExplorerLink link } && Results.SelectedItem is ExplorerItem current)
        {
            history.Push((current, Query.Text, Kind, StatusFilter.SelectedIndex));
            Open(link.Target.Section, link.Target);
        }
    }

    private async void CreateFunction(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async void ChangeFunction(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is ExplorerItem { Function: { } function }) await EditAsync(function);
    }

    private async Task EditAsync(BuildingFunction? function)
    {
        var dialog = new FunctionEditor(explorer.Functions, function, Label) { XamlRoot = XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && IsLoaded)
            await LoadProjectAsync(explorer.Functions.ProjectId, dialog.FunctionId);
    }

    private void GoBack(object sender, RoutedEventArgs e)
    {
        if (history.TryPop(out var previous))
            Open(previous.Item.Section, previous.Item, previous.Query, previous.Kind, previous.Status);
    }
}
