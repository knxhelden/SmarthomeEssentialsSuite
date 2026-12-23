using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
    private readonly CancellationTokenSource lifetime = new();
    private Guid[] selected = [];

    public sealed record Row(MappingDevice Device, string Status);

    public DeviceMappingDialog(DeviceTypePreparation preparation)
    {
        this.preparation = preparation;
        devices = preparation.Collect();
        InitializeComponent();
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
            lifetime.Cancel();
            lifetime.Dispose();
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
        selected = scope.Selected.Select(d => d.Id).ToArray();
        Rows.ItemsSource = scope.Selected.Select(d => new Row(d, Label(d.Status.ToString()))).ToArray();
        IsPrimaryButtonEnabled = selected.Length > 0;
        Notice.Text = Label(scope.Total == 0 ? "Empty" : selected.Length == 0 ? "Excluded" : "Hint");
    }

    private async void Start(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (!IsPrimaryButtonEnabled) return;
        IsPrimaryButtonEnabled = IncludeAssigned.IsEnabled = false;
        Steps.ShowStep(MappingStep.Detection);
        var token = lifetime.Token;
        try
        {
            using var scope = App.Services.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<KnxDeviceTypeSuggestionService>();
            var results = await service.SuggestAsync(preparation.ProjectId, selected, token);
            token.ThrowIfCancellationRequested();
            var matches = results.Where(r => r.Recommendation.Status == DeviceTypeStatus.Matched)
                .Select(r => r.DeviceId).Distinct().Count();
            Notice.Text = string.Format(Label("Summary"), matches, selected.Length);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            Notice.Text = Label("Error");
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsPrimaryButtonEnabled = IncludeAssigned.IsEnabled = true;
                Steps.ShowStep(MappingStep.Preparation);
            }
        }
    }
}
