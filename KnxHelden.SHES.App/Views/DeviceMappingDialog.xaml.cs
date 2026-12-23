using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.App.Components;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Observables;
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
        var maxWidth = review?.Rework is { Count: > 0 } ? 1480 : 920;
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
        ClearPanel.Visibility = step == MappingStep.Detection && review != null ? Visibility.Visible : Visibility.Collapsed;
        DetectionPanel.Visibility = step == MappingStep.Detection && review == null ? Visibility.Visible : Visibility.Collapsed;
        ReviewPanel.Visibility = step == MappingStep.Review ? Visibility.Visible : Visibility.Collapsed;
        if (step != MappingStep.Review) NextButton.Content = startLabel;
        Resize(XamlRoot, null);
        NextButton.IsEnabled = review != null;
        Viewport.ChangeView(0, 0, null, true);
    }

    private void DetectionFailed(string key)
    {
        DetectionProgress.IsIndeterminate = false;
        Processed.Text = string.Empty;
        CurrentDevice.Text = Label(key);
        NextButton.Content = Label("Retry");
        NextButton.IsEnabled = true;
    }

    private void Report(DeviceDetectionProgress value)
    {
        DetectionProgress.IsIndeterminate = false;
        DetectionProgress.Value = value.Completed;
        Processed.Text = string.Format(Label("Processed"), value.Completed, value.Total);
        if (value.CurrentDeviceId != null)
        {
            var device = selected[value.Completed];
            CurrentDevice.Text = $"{device.Address}   {device.Name} · {device.Manufacturer} · {device.OrderNumber}";
        }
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
        UpdateHandoff();
        ShowStep(MappingStep.Detection);
    }

    private void UpdateHandoff()
    {
        if (review == null) return;
        var count = review.SelectedCount;
        SelectAll.IsChecked = count == 0 ? false : count == review.ClearMatches.Count ? true : null;
        HandoffCount.Text = string.Format(Label("Handoff"), review.SelectedCount, review.Rows.Count - review.SelectedCount);
    }

    private void ToggleAll(object sender, RoutedEventArgs args)
    {
        if (review != null) review.SelectAllClear(review.SelectedCount != review.ClearMatches.Count);
    }

    private void OnReviewChanged()
    {
        if (review?.Rework == null) { UpdateHandoff(); return; }
        UpdateAction();
        if (review.SortColumn is ReviewColumn.Target or ReviewColumn.Status)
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
        Comparisons.ItemsSource = review.Visible(null, string.Empty);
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
            button.Content = new TextBlock { Text = (column == ReviewColumn.Selected ? "☑" : label) + arrow,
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

    private void UnlockRow(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: DeviceReviewRow row }) return;
        row.Unlock();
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

        DetectionProgress.Maximum = selected.Count;
        DetectionProgress.Value = 0;
        DetectionProgress.IsIndeterminate = true;
        Processed.Text = string.Format(Label("Processed"), 0, selected.Count);
        CurrentDevice.Text = Label("Loading");
        ShowStep(MappingStep.Detection);
        try
        {
            var services = App.Services;
            var projectId = preparation.ProjectId;
            await run.StartAsync(selected, async (ids, token, progress) =>
            {
                using var scope = services.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<KnxDeviceTypeSuggestionService>();
                return await service.SuggestAsync(projectId, ids, token, progress);
            }, Report);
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
