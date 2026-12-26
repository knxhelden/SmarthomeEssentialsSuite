using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.App.Components;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;

namespace KnxHelden.SHES.App.Views;

public sealed partial class DeviceMappingDialog : ContentDialog
{
    private readonly ResourceLoader resources = App.Services.GetRequiredService<ResourceLoader>();
    private readonly DeviceTypePreparation preparation;
    private readonly IReadOnlyList<MappingDevice> devices;
    private readonly DeviceMappingRun run = new();
    private readonly string startLabel;
    private IReadOnlyList<MappingDevice> selected = [];
    private bool closed;

    public sealed record Row(MappingDevice Device, string Status);
    private DeviceMappingReview? review;

    public DeviceMappingDialog(DeviceTypePreparation preparation)
    {
        this.preparation = preparation;
        devices = preparation.Collect();
        InitializeComponent();
        startLabel = Label("Next");
        NextButton.Content = startLabel;
        Closing += (_, _) =>
        {
            closed = true;
            run.Cancel();
        };
        LocationName.Text = preparation.Selection.Location!.Name;
        Refresh();
    }

    private void CloseDialog(object sender, RoutedEventArgs args) => Hide();

    private void ChangeFilter(object sender, RoutedEventArgs args) => Refresh();

    private string Label(string key) => resources.GetString("DeviceMapping_" + key);

    internal async Task OpenAsync()
    {
        Resize(XamlRoot, null);
        XamlRoot.Changed += Resize;
        try { await ShowAsync(); }
        finally
        {
            XamlRoot.Changed -= Resize;
            run.Cancel();
        }
    }

    private void Resize(XamlRoot root, XamlRootChangedEventArgs? args)
    {
        const int maxWidth = 920;
        Form.Width = Math.Clamp(root.Size.Width - 120, 740, maxWidth);
        Viewport.MaxHeight = Math.Clamp(root.Size.Height - 220, 180, 640);
        Viewport.MaxWidth = Math.Clamp(root.Size.Width - 108, 200, maxWidth + 10);
    }

    private void Refresh()
    {
        var scope = DeviceTypePreparation.Filter(devices, IncludeAssigned.IsChecked == true);
        Total.Text = scope.Total.ToString();
        Reviewed.Text = scope.Reviewed.ToString();
        IncludeAssigned.Visibility = devices.Any(d => d.Status == MappingStatus.Assigned) ? Visibility.Visible : Visibility.Collapsed;
        SelectedCount.Text = scope.Selected.Count.ToString();
        selected = scope.Selected;
        Rows.ItemsSource = scope.Selected.Select(d => new Row(d, Label(d.Status.ToString()))).ToArray();
        NextButton.IsEnabled = selected.Count > 0;
        Notice.Text = Label(scope.Total == 0 ? "Empty" : selected.Count == 0 ? "Excluded" : "Hint");
    }

    private void ShowStep(MappingStep step)
    {
        Steps.ShowStep(step);
        PreparationPanel.Visibility = step == MappingStep.Preparation ? Visibility.Visible : Visibility.Collapsed;
        ClearPanel.Visibility = step == MappingStep.Detection ? Visibility.Visible : Visibility.Collapsed;
        ReviewPanel.Visibility = step == MappingStep.Review ? Visibility.Visible : Visibility.Collapsed;
        if (step != MappingStep.Review) NextButton.Content = startLabel;
        Resize(XamlRoot, null);
        NextButton.IsEnabled = true;
        Viewport.ChangeView(0, 0, null, true);
    }

    private void DetectionFailed(string key)
    {
        IncludeAssigned.IsEnabled = true;
        Notice.Text = Label(key);
        NextButton.Content = Label("Retry");
        NextButton.IsEnabled = true;
    }

    private void OpenReview()
    {
        review = new DeviceMappingReview(run.Results, ProjectItemDevicesComponent.GetDeviceTypeLabel,
            key => resources.GetString(key));
        review.Changed += OnReviewChanged;
        var count = review.ClearMatches.Count;
        ClearRows.ItemsSource = review.ClearMatches;
        ClearTable.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetectionSummary.Text = string.Format(Label("ClearCount"), count);
        DetectionHint.Text = Label(count > 0 ? "ClearHint" : "NoClear");
        ShowStep(MappingStep.Detection);
    }

    private void OnReviewChanged()
    {
        if (review?.Rework == null) return;
        UpdateAction();
        if (review.SortColumn == ReviewColumn.Target)
            DispatcherQueue.TryEnqueue(UpdateReview);
    }

    private void UpdateAction()
    {
        if (review == null) return;
        NextButton.Content = review.PendingCount == 0 ? Label("Finish") : string.Format(Label("Apply"), review.PendingCount);
    }

    private void UpdateReview()
    {
        if (closed || review == null) return;
        Comparisons.ItemsSource = review.Visible(string.Empty);
        UpdateAction();
    }

    private void UpdateHeaders()
    {
        if (review == null) return;
        foreach (var button in SortHeaders.Children.OfType<Button>())
        {
            var column = Enum.Parse<ReviewColumn>((string)button.Tag);
            var label = Label("Column" + column);
            var arrow = review.SortColumn != column ? "" : review.Descending ? " ↓" : " ↑";
            button.Content = new TextBlock { Text = label + arrow,
                TextWrapping = TextWrapping.Wrap };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label + arrow);
            ToolTipService.SetToolTip(button, label);
        }
    }

    private void SortReview(object sender, RoutedEventArgs args)
    {
        if (review == null) return;
        review.Sort(Enum.Parse<ReviewColumn>((string)((Button)sender).Tag));
        UpdateHeaders();
        UpdateReview();
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        if (closed || run.IsRunning || !NextButton.IsEnabled) return;
        if (review != null)
        {
            if (review.Rework == null)
            {
                review.BeginRework();
                ClearRows.ItemsSource = null;
                var count = review.Rework!.Count;
                ReworkTable.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
                ReworkSummary.Text = count > 0 ? string.Format(Label("ReworkCount"), count) : Label("NoRework");
                SaveHint.Text = Label(count > 0 ? "SaveHint" : "SelectionHint");
                UpdateHeaders();
                UpdateReview();
                ShowStep(MappingStep.Review);
                return;
            }

            try
            {
                if (review.PendingCount > 0)
                    preparation.ApplySelected(App.Services.GetRequiredService<IProjectItemRepository>(), review);
                Hide();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                SaveError.IsOpen = true;
            }
            return;
        }

        NextButton.IsEnabled = false;
        IncludeAssigned.IsEnabled = false;
        try
        {
            var services = App.Services;
            var projectId = preparation.ProjectId;
            await run.StartAsync(selected, async (ids, token) =>
            {
                using var scope = services.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<KnxDeviceTypeSuggestionService>();
                return await service.SuggestAsync(projectId, ids, token);
            });
            if (closed) return;
            OpenReview();
        }
        catch (OperationCanceledException)
        {
            if (closed) return;
            DetectionFailed("Cancelled");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (closed) return;
            DetectionFailed("Error");
        }
    }
}
