using System;
using System.Linq;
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

public sealed partial class SettingsView
{
    private readonly ResourceLoader catalogResources = App.Services.GetRequiredService<ResourceLoader>();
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
        TypeFilter.ItemsSource = typeLabels.Prepend(Label("All")).ToArray();
        TypeFilter.SelectedIndex = 0;
    }

    private void FilterType(object sender, SelectionChangedEventArgs e) => ShowRules();
    private void FilterText(object sender, TextChangedEventArgs e) => ShowRules();

    private OfficialCatalog? official;

    private void LoadOfficial(Expander sender, ExpanderExpandingEventArgs args)
    {
        official = OfficialCatalog.Current;
        ShowRules();
    }

    private void ShowRules()
    {
        if (TextRules == null || TypeFilter.SelectedIndex < 0 || official == null) return;
        bool Filter(DeviceType type) => TypeFilter.SelectedIndex == 0 || type == types[TypeFilter.SelectedIndex - 1];
        bool Matches(string text) => text.Contains(TextSearch.Text.Trim(), StringComparison.CurrentCultureIgnoreCase);
        OfficialSummary.Text = official.Version == 0 ? Label("Unavailable")
            : string.Format(Label("VersionSummary"), official.Version, official.Products.Count);
        var products = official.Products.Where(p => Filter(p.Value))
            .Select(p => $"{p.Key.ManufacturerId} · {p.Key.OrderNumber} · {TypeName(p.Value)}")
            .Where(Matches).Order().ToArray();
        OfficialProducts.ItemsSource = products;
        OfficialProducts.Visibility = products.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var rows = official.Rules.Where(r => Filter(r.DeviceType))
            .Select(r => $"{TypeName(r.DeviceType)} · {Label(r.Specificity == RuleSpecificity.Specific ? "Specific" : "Generic")} · {r.Id}\n{string.Join(", ", r.Keywords)}")
            .Where(Matches).ToArray();
        TextRules.ItemsSource = rows;
        RuleCount.Text = string.Format(Label("Count"), rows.Length, official.Rules.Count);
    }

    private PersonalRuleRow Row(CatalogEntry entry)
    {
        var (manufacturer, product) = names(entry);
        var title = $"{manufacturer ?? Label("NoManufacturer")} ({entry.ManufacturerId}) · {product ?? Label("NoProduct")}";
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

    private async void LoadPersonal(Expander sender, ExpanderExpandingEventArgs args) =>
        await RunCatalog(_ => Task.CompletedTask);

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
        var changes = catalog.Preview(await FileIO.ReadTextAsync(file));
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
        var picker = new FileSavePicker { SuggestedFileName = "SHES-personal" };
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeChoices.Add("JSON", new[] { ".json" });
        var file = await picker.PickSaveFileAsync();
        if (file == null) return;
        await FileIO.WriteTextAsync(file, catalog.Export());
        CatalogStatus.Text = Label("Exported");
    });
}
