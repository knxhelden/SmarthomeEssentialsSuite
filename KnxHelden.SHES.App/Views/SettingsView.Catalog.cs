using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using KnxHelden.SHES.App.Components;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace KnxHelden.SHES.App.Views;

public sealed class PersonalRuleRow(CatalogEntry entry, string title, string subtitle)
{
    public CatalogEntry Entry { get; set; } = entry;
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
}

public sealed record TextRuleRow(string DeviceTypeName, string Keywords);

public sealed partial class SettingsView
{
    private readonly ResourceLoader catalogResources = App.Services.GetRequiredService<ResourceLoader>();
    private readonly CatalogUpdateService updates = App.Services.GetRequiredService<CatalogUpdateService>();
    private readonly ProductSuggestionService suggestions = App.Services.GetRequiredService<ProductSuggestionService>();
    private string Label(string key) => catalogResources.GetString("Catalog_" + key);
    private readonly DeviceType[] types = Enum.GetValues<DeviceType>().Where(t => t != DeviceType.Unknown)
        .OrderBy(TypeName, StringComparer.CurrentCultureIgnoreCase).ToArray();
    private string[] typeLabels = [];
    private PersonalRuleRow[] personal = [];
    private Func<CatalogEntry, PersonalCatalog.Names> names = _ => new(null, null);

    private static string TypeName(DeviceType type) => ProjectItemDevicesComponent.GetDeviceTypeLabel(type);
    private string Decision(DeviceType? type) => type.HasValue ? TypeName(type.Value) : Label("Conflict");

    private void InitializeCatalog()
    {
        typeLabels = types.Select(TypeName).ToArray();
        Loaded += (_, _) =>
        {
            updates.Changed += UpdateChanged;
            if (official != null) RefreshOfficial();
        };
        Unloaded += (_, _) => updates.Changed -= UpdateChanged;
    }

    private void UpdateChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (IsLoaded && official != null) RefreshOfficial();
    });

    private async void ChangeAutomatic(object sender, RoutedEventArgs args)
    {
        if (CatalogAutomatic.IsOn == updates.State.Automatic) return;
        updates.SetAutomatic(CatalogAutomatic.IsOn);
        if (updates.State.Automatic) await updates.CheckAsync(false);
    }

    private async void CheckCatalog(object sender, RoutedEventArgs args) => await updates.CheckAsync(true);

    private void FilterText(object sender, TextChangedEventArgs e) => ShowRules();

    private OfficialCatalog? official;

    private void LoadOfficial(Expander sender, ExpanderExpandingEventArgs args) => RefreshOfficial();

    private void RefreshOfficial()
    {
        official = OfficialCatalog.Current;
        var state = updates.State;
        CatalogAutomatic.IsOn = state.Automatic;
        CatalogCheck.IsEnabled = !updates.IsChecking;
        var message = string.Format(Label(state.Result.ToString()), official.Version);
        OfficialUpdateStatus.Text = updates.IsChecking ? Label("Checking")
            : state.LastCheck is { } time ? string.Format(Label("LastCheck"), time.ToLocalTime().ToString("g"), message)
            : message;
        ShowRules();
    }

    private void ShowRules()
    {
        if (TextRules == null || official == null) return;
        bool Matches(string text) => text.Contains(TextSearch.Text.Trim(), StringComparison.CurrentCultureIgnoreCase);
        OfficialSummary.Text = official.Version == 0 ? Label("Unavailable")
            : string.Format(Label("VersionSummary"), official.Version, official.Products.Count, official.Rules.Count);
        var products = official.Products
            .Select(p => $"{p.Key.ManufacturerName} · {p.Key.OrderNumber} · {TypeName(p.Value)}")
            .Where(Matches).Order().ToArray();
        OfficialProducts.ItemsSource = products;
        OfficialProducts.Visibility = products.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var keywordFormat = Label("Keywords");
        var rows = official.Rules
            .Select(r => new TextRuleRow(TypeName(r.DeviceType), string.Join(", ", r.Keywords)))
            .Where(row => Matches(row.DeviceTypeName) || Matches(row.Keywords))
            .Select(row => row with { Keywords = string.Format(keywordFormat, row.Keywords) }).ToArray();
        TextRules.ItemsSource = rows;
        RuleCount.Text = string.Format(Label("RuleCount"), rows.Length, official.Rules.Count);
    }

    private PersonalRuleRow Row(CatalogEntry entry)
    {
        var (manufacturer, product) = names(entry);
        var title = $"{manufacturer ?? entry.ManufacturerName} · {product ?? Label("NoProduct")}";
        var subtitle = $"{Label("Article")} {entry.OrderNumber}";
        return new(entry, title, subtitle);
    }

    private string Describe(CatalogEntry entry)
    {
        var row = Row(entry);
        return $"{row.Title}\n{row.Subtitle} · {Decision(entry.Type)}";
    }

    private void FilterPersonal(object sender, TextChangedEventArgs e) => ShowPersonal();

    private void ShowPersonal()
    {
        if (PersonalList == null) return;
        var query = PersonalSearch.Text.Trim();
        bool Matches(string value) => value.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        var visible = personal.Where(r => Matches(r.Title) || Matches(r.Subtitle) || Matches(Decision(r.Entry.Type))).ToArray();
        PersonalList.ItemsSource = visible;
        PersonalCount.Text = string.Format(Label("Count"), visible.Length, personal.Length);
    }

    private async Task RunCatalog(Func<PersonalCatalog, Task> action)
    {
        CatalogStatus.Text = "";
        try
        {
            using var scope = App.Services.CreateScope();
            var catalog = new PersonalCatalog(scope.ServiceProvider.GetRequiredService<ShesDbContext>());
            names = catalog.LoadNames();
            await action(catalog);
            names = catalog.LoadNames();
            personal = catalog.Read().Select(Row).ToArray();
            ShowPersonal();
        }
        catch (JsonException) { CatalogStatus.Text = Label("Invalid"); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            CatalogStatus.Text = Label("Error");
        }
    }

    private async void LoadPersonal(Expander sender, ExpanderExpandingEventArgs args)
    {
        SharingPending.Visibility = suggestions.Available ? Visibility.Collapsed : Visibility.Visible;
        RefreshSharing();
        await RunCatalog(async catalog =>
        {
            var migration = catalog.Migration;
            if (!migration.Required) return;
            var corrections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var plan = await ResolveLegacy(() => migration.Preview(corrections), corrections);
            if (plan != null)
            {
                if (!catalog.HasManufacturers(plan.Select(p => p.Entry))) { CatalogStatus.Text = Label("NoManufacturer"); return; }
                var details = string.Join("\n\n", plan.Select(p => Describe(p.Entry)));
                var preview = new ScrollViewer { MaxHeight = 340, Content = Paragraph(details) };
                if (await Dialog("Preview", "Apply", preview).ShowAsync() == ContentDialogResult.Primary)
                    migration.Apply(plan, corrections);
            }
            if (migration.Required) CatalogStatus.Text = Label("ReviewRequired");
        });
    }

    private async Task<T[]?> ResolveLegacy<T>(Func<T[]> preview, Dictionary<string, string> corrections)
    {
        using var scope = App.Services.CreateScope();
        var manufacturers = scope.ServiceProvider.GetRequiredService<ShesDbContext>().Manufacturers
            .AsNoTracking().OrderBy(m => m.Name).Select(m => m.Name).ToArray();
        while (true)
        {
            try { return preview(); }
            catch (UnresolvedManufacturerException ex)
            {
                var input = new ComboBox
                {
                    Header = string.Format(Label("ResolveManufacturer"), ex.OrderNumber),
                    ItemsSource = manufacturers, HorizontalAlignment = HorizontalAlignment.Stretch
                };
                if (await Dialog("Preview", "Apply", input).ShowAsync() != ContentDialogResult.Primary) return null;
                if (input.SelectedItem is not string selected) return null;
                corrections[ex.Reference] = selected;
            }
        }
    }

    private void ChangeSharing(object sender, RoutedEventArgs args)
    {
        try { suggestions.Enabled = ShareProducts.IsOn; }
        catch (System.Data.Common.DbException)
        {
            RefreshSharing();
            SharingError.Text = Label("SharingError");
            SharingError.Visibility = Visibility.Visible;
            return;
        }
        SharingError.Visibility = Visibility.Collapsed;
    }

    private void RefreshSharing()
    {
        ShareProducts.Toggled -= ChangeSharing;
        try
        {
            ShareProducts.IsOn = suggestions.Enabled;
            ShareProducts.IsEnabled = true;
            SharingError.Visibility = Visibility.Collapsed;
        }
        catch (System.Data.Common.DbException)
        {
            ShareProducts.IsEnabled = false;
            SharingError.Text = Label("SharingError");
            SharingError.Visibility = Visibility.Visible;
        }
        finally { ShareProducts.Toggled += ChangeSharing; }
    }

    private ContentDialog Dialog(string title, string accept, object content) => new()
    {
        XamlRoot = XamlRoot, Title = Label(title), Content = content,
        PrimaryButtonText = Label(accept), CloseButtonText = Label("Cancel")
    };

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private void BindPersonalType(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        // Recycled list items must not save the previous row's selection.
        var picker = (ComboBox)sender;
        picker.SelectionChanged -= EditPersonal;
        if (args.NewValue is not PersonalRuleRow row) return;
        picker.ItemsSource = typeLabels;
        picker.PlaceholderText = Label("Conflict") + " · " + Label("Choose");
        picker.SelectedIndex = Array.IndexOf(types, row.Entry.Type ?? DeviceType.Unknown);
        picker.SelectionChanged += EditPersonal;
    }

    private void EditPersonal(object sender, SelectionChangedEventArgs args)
    {
        if (sender is not ComboBox { DataContext: PersonalRuleRow row, SelectedIndex: >= 0 } picker) return;
        var type = types[picker.SelectedIndex];
        if (type == row.Entry.Type) return;
        CatalogStatus.Text = "";
        try
        {
            using var scope = App.Services.CreateScope();
            var catalog = new PersonalCatalog(scope.ServiceProvider.GetRequiredService<ShesDbContext>());
            catalog.Resolve(row.Entry, type);
            row.Entry = row.Entry with { Type = type };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            picker.SelectedIndex = Array.IndexOf(types, row.Entry.Type ?? DeviceType.Unknown);
            CatalogStatus.Text = Label("Error");
            return;
        }
        if (!string.IsNullOrWhiteSpace(PersonalSearch.Text)) ShowPersonal();
    }

    private async void DeletePersonal(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PersonalRuleRow selected }) return;
        var entry = selected.Entry;
        if (await Dialog("DeleteTitle", "ConfirmDelete", Paragraph(Describe(entry))).ShowAsync() == ContentDialogResult.Primary)
            await RunCatalog(c => { c.Delete(entry); return Task.CompletedTask; });
    }

    private async void ImportPersonal(object sender, RoutedEventArgs e) => await RunCatalog(async catalog =>
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeFilter.Add(".json");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        var json = await FileIO.ReadTextAsync(file);
        var corrections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var changes = await ResolveLegacy(() => catalog.Preview(json, corrections), corrections);
        if (changes == null) return;
        if (!catalog.HasManufacturers(changes.Select(c => c.Incoming))) { CatalogStatus.Text = Label("NoManufacturer"); return; }
        if (changes.Length == 0) { CatalogStatus.Text = Label("Unchanged"); return; }
        var added = changes.Count(c => c.Before == null);
        var summary = string.Format(Label("Summary"), added, changes.Length - added);
        var details = changes.OrderBy(c => c.Before == null).Select(c => c.Before == null
            ? Describe(c.Incoming) : Describe(c.Before) + " → " + Decision(c.Incoming.Type));
        summary += "\n\n" + string.Join("\n\n", details);
        var preview = new ScrollViewer { MaxHeight = 340, Content = Paragraph(summary) };
        if (await Dialog("Preview", "Apply", preview).ShowAsync() != ContentDialogResult.Primary) return;
        catalog.Apply(changes);
        CatalogStatus.Text = Label("Imported");
    });

    private async void ExportPersonal(object sender, RoutedEventArgs e) => await RunCatalog(async catalog =>
    {
        if (catalog.Migration.Required) { CatalogStatus.Text = Label("ReviewRequired"); return; }
        var picker = new FileSavePicker { SuggestedFileName = "SHES-personal" };
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeChoices.Add("JSON", new[] { ".json" });
        var file = await picker.PickSaveFileAsync();
        if (file == null) return;
        await FileIO.WriteTextAsync(file, catalog.Export());
        CatalogStatus.Text = Label("Exported");
    });
}
