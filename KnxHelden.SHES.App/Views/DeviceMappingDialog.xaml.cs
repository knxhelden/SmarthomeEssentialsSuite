using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.App.Components;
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
    public sealed record ComparisonRow(MappingDevice Device, string Current, string Proposal);

    public DeviceMappingDialog(DeviceTypePreparation preparation)
    {
        this.preparation = preparation;
        devices = preparation.Collect();
        InitializeComponent();
        startLabel = PrimaryButtonText;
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
        Form.Width = Math.Clamp(root.Size.Width - 120, 740, 920);
        Viewport.MaxHeight = Math.Clamp(root.Size.Height - 220, 180, 640);
        Viewport.MaxWidth = Math.Clamp(root.Size.Width - 108, 200, 930);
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
        IsPrimaryButtonEnabled = selected.Count > 0;
        Notice.Text = Label(scope.Total == 0 ? "Empty" : selected.Count == 0 ? "Excluded" : "Hint");
    }

    private void ShowStep(MappingStep step)
    {
        Steps.ShowStep(step);
        PreparationPanel.Visibility = step == MappingStep.Preparation ? Visibility.Visible : Visibility.Collapsed;
        DetectionPanel.Visibility = step == MappingStep.Detection ? Visibility.Visible : Visibility.Collapsed;
        ReviewPanel.Visibility = step == MappingStep.Review ? Visibility.Visible : Visibility.Collapsed;
        PrimaryButtonText = step == MappingStep.Review ? Label("Back") : startLabel;
        IsPrimaryButtonEnabled = step != MappingStep.Detection && selected.Count > 0;
        Viewport.ChangeView(0, 0, null, true);
    }

    private void Stop(object sender, RoutedEventArgs args)
    {
        StopButton.IsEnabled = false;
        run.Cancel();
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

    private ComparisonRow CreateRow(MappingComparison comparison)
    {
        var device = comparison.Device;
        var current = ProjectItemDevicesComponent.GetDeviceTypeLabel(device.CurrentType);
        if (device.IsManual) current = string.Format(Label("ManualType"), current);
        var proposal = comparison.Proposal.Status switch
        {
            DeviceTypeStatus.Matched => ProjectItemDevicesComponent.GetDeviceTypeLabel(comparison.Proposal.Type),
            DeviceTypeStatus.Ambiguous => Label("Conflict"),
            _ => Label("NoProposal")
        };
        return new(device, current, proposal);
    }

    private async void Start(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (closed || run.IsRunning || !IsPrimaryButtonEnabled) return;
        if (ReviewPanel.Visibility == Visibility.Visible)
        {
            Comparisons.ItemsSource = null;
            ShowStep(MappingStep.Preparation);
            Refresh();
            return;
        }

        StopButton.IsEnabled = true;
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
            var matches = run.Results.Count(r => r.Proposal.Status == DeviceTypeStatus.Matched);
            Summary.Text = string.Format(Label("Summary"), matches, selected.Count);
            Comparisons.ItemsSource = run.Results.Select(CreateRow).ToArray();
            ShowStep(MappingStep.Review);
        }
        catch (OperationCanceledException)
        {
            if (closed) return;
            ShowStep(MappingStep.Preparation);
            Notice.Text = Label("Cancelled");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (closed) return;
            ShowStep(MappingStep.Preparation);
            Notice.Text = Label("Error");
        }
    }
}
