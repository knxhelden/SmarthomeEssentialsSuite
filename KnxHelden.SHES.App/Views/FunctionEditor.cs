using KnxHelden.SHES.Data;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.Views;

// All controls edit a detached draft. Cancelling leaves the explorer snapshot untouched.
internal sealed class FunctionEditor : ContentDialog
{
    private readonly Dictionary<ComboBox, List<FunctionChoice>> choicesByBox = new();
    private readonly FunctionCatalog catalog;
    private readonly Func<string, string> label;
    private readonly BuildingFunction? original;
    private readonly TextBox name = new() { MaxLength = 180 };
    private readonly ComboBox site, kind, location, status;
    private readonly StackPanel form = new() { Spacing = 12 };
    private readonly StackPanel signals = new() { Spacing = 16 };
    private readonly StackPanel ports = new() { Spacing = 16 };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly List<Func<KnxSignalBinding>> bindings = [];
    private readonly List<Func<FunctionPort>> outputs = [];
    private readonly KnxFunctionKind[] kinds = Enum.GetValues<KnxFunctionKind>();
    private readonly FunctionStatus[] states = [FunctionStatus.Draft, FunctionStatus.Confirmed, FunctionStatus.Rejected];
    public Guid FunctionId { get; }

    public FunctionEditor(FunctionCatalog catalog, BuildingFunction? original, Func<string, string> label)
    {
        this.catalog = catalog;
        this.original = original;
        this.label = label;
        FunctionId = original?.Id ?? Guid.NewGuid();
        Title = label(original == null ? "NewFunction" : "EditFunction");
        PrimaryButtonText = label("Save");
        CloseButtonText = label("Cancel");
        var layout = new Grid { RowSpacing = 10, MinWidth = 360 };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(new ScrollViewer { Content = form, Padding = new Thickness(0, 0, 14, 0), MaxHeight = 480 });
        Grid.SetRow(message, 1);
        layout.Children.Add(message);
        Content = layout;

        name.Header = label("FunctionName");
        name.Text = original?.Name ?? "";
        site = Picker("Installation");
        Fill(site, catalog.Sites, original?.InstallationId ?? catalog.Sites[0].Id, false);
        location = Picker("Location");
        Fill(location, catalog.Locations, original?.LocationId);
        kind = Picker("FunctionKind");
        kind.ItemsSource = kinds.Select(k => label(k.ToString())).ToArray();
        kind.SelectedIndex = original == null ? 0 : Array.FindIndex(kinds, k => k.ToString() == original.Kind);
        status = Picker("Status");
        status.ItemsSource = states.Select(s => label(s.ToString())).ToArray();
        status.SelectedIndex = original?.Status switch
        {
            FunctionStatus.Confirmed => 1,
            FunctionStatus.Rejected => 2,
            _ => 0
        };
        form.Children.Add(name);
        form.Children.Add(status);
        form.Children.Add(kind);
        form.Children.Add(site);
        form.Children.Add(location);
        form.Children.Add(new TextBlock { Text = label("SignalsHelp"), TextWrapping = TextWrapping.Wrap });
        form.Children.Add(signals);
        form.Children.Add(ActionButton("AddSignal", () => AddSignal(null)));
        form.Children.Add(new TextBlock { Text = label("PortHelp"), TextWrapping = TextWrapping.Wrap });
        form.Children.Add(ports);
        form.Children.Add(ActionButton("AddPort", () => AddPort(null)));
        if (original != null)
        {
            foreach (var b in original.Bindings.OrderBy(b => b.Role)) AddSignal(b);
            foreach (var p in original.Ports) AddPort(p);
        }
        UpdateLocks();
        PrimaryButtonClick += Save;
    }

    private void UpdateLocks()
    {
        site.IsEnabled = original == null && bindings.Count == 0 && outputs.Count == 0;
        kind.IsEnabled = bindings.Count == 0;
    }

    private ComboBox Picker(string key) => new()
    {
        Header = label(key), HorizontalAlignment = HorizontalAlignment.Stretch,
        IsTextSearchEnabled = true, MaxDropDownHeight = 320
    };

    private Button ActionButton(string key, Action action)
    {
        var button = new Button { Content = label(key) };
        button.Click += (_, _) => action();
        return button;
    }

    private void Fill(ComboBox box, IEnumerable<FunctionChoice> choices, Guid? selected = null, bool optional = true)
    {
        var list = choices.ToList();
        if (optional) list.Insert(0, new(Guid.Empty, "—"));
        choicesByBox[box] = list;
        box.ItemsSource = list.Select(x => x.Title).ToArray();
        box.SelectedIndex = Math.Max(0, list.FindIndex(x => x.Id == selected));
    }

    private Guid? Id(ComboBox box) =>
        choicesByBox.TryGetValue(box, out var choices) && box.SelectedIndex >= 0 && box.SelectedIndex < choices.Count &&
        choices[box.SelectedIndex].Id != Guid.Empty ? choices[box.SelectedIndex].Id : null;

    private void AddSignal(KnxSignalBinding? existing)
    {
        var roles = FunctionCatalog.Roles(kinds[kind.SelectedIndex]);
        var role = Picker("Role");
        role.ItemsSource = roles.Select(x => label(x.ToString())).ToArray();
        role.SelectedIndex = Math.Max(0, Array.FindIndex(roles, x => x.ToString() == existing?.Role));
        var address = Picker("Address");
        var obj = Picker("Object");
        var type = Picker("Dpt");
        var target = new CheckBox { Content = label("Target"), IsChecked = existing?.IsTarget ?? true };
        var read = new CheckBox { Content = label("AllowRead"), IsChecked = existing?.AllowRead ?? false };
        Fill(address, catalog.Addresses.Where(a => a.Parent == Id(site)), existing?.GroupAddressId);
        void Types(Guid? selected = null)
        {
            if (role.SelectedIndex < 0) return;
            var current = roles[role.SelectedIndex];
            target.IsEnabled = FunctionCatalog.Command(current);
            if (!target.IsEnabled) target.IsChecked = false;
            var options = catalog.AvailableTypes(Id(address) ?? Guid.Empty, Id(obj), current).ToList();
            Fill(type, options, selected ?? (options.Count == 1 ? options[0].Id : null));
        }
        void Objects(Guid? selected = null)
        {
            Fill(obj, Id(address) is Guid id ? catalog.Objects[id] : [], selected);
        }
        Objects(existing?.ComObjectId);
        Types(existing?.DptId);
        address.SelectionChanged += (_, _) => { Objects(); Types(); };
        obj.SelectionChanged += (_, _) => Types();
        role.SelectionChanged += (_, _) =>
        {
            if (role.SelectedIndex < 0) return;
            Types();
            target.IsChecked = target.IsEnabled;
        };
        Func<KnxSignalBinding> build = () => new()
        {
            Role = roles[role.SelectedIndex].ToString(), GroupAddressId = Id(address) ?? Guid.Empty,
            ComObjectId = Id(obj), DptId = Id(type), IsTarget = target.IsChecked == true,
            AllowRead = read.IsChecked == true
        };
        bindings.Add(build);
        var row = new StackPanel { Spacing = 6 };
        foreach (var control in new Control[] { role, address, obj, type, target, read }) row.Children.Add(control);
        row.Children.Add(ActionButton("Remove", () =>
        {
            signals.Children.Remove(row);
            bindings.Remove(build);
            UpdateLocks();
        }));
        signals.Children.Add(row);
        UpdateLocks();
    }

    private void AddPort(FunctionPort? existing)
    {
        var device = Picker("Device");
        var channel = Picker("Channel");
        var output = new TextBox { Header = label("Output"), Text = existing?.Output ?? "", MaxLength = 80 };
        Fill(device, catalog.Devices.Where(d => d.Parent == Id(site)).OrderBy(d => d.Title), existing?.ParticipantId);
        void Channels(Guid? selected = null) =>
            Fill(channel, catalog.Channels.Where(c => c.Parent == Id(device)), selected);
        Channels(existing?.ChannelId);
        device.SelectionChanged += (_, _) => Channels();
        Func<FunctionPort> build = () => new()
        {
            ParticipantId = Id(device) ?? Guid.Empty, ChannelId = Id(channel), Output = output.Text
        };
        outputs.Add(build);
        var row = new StackPanel { Spacing = 6 };
        row.Children.Add(device);
        row.Children.Add(channel);
        row.Children.Add(output);
        row.Children.Add(ActionButton("Remove", () =>
        {
            ports.Children.Remove(row);
            outputs.Remove(build);
            UpdateLocks();
        }));
        ports.Children.Add(row);
        UpdateLocks();
    }

    private async void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        args.Cancel = true;
        try
        {
            var draft = new BuildingFunction
            {
                Id = FunctionId, Name = name.Text, ProjectId = catalog.ProjectId,
                InstallationId = Id(site) ?? Guid.Empty, LocationId = Id(location),
                Status = states[status.SelectedIndex], Kind = kinds[kind.SelectedIndex].ToString(),
                SuggestionKey = original?.SuggestionKey,
                Bindings = bindings.Select(build => build()).ToList(),
                Ports = outputs.Select(build => build()).ToList()
            };
            if (catalog.Check(draft, draft.Status == FunctionStatus.Confirmed) is string issue)
            {
                message.Text = label("Issue" + issue);
                return;
            }
            form.IsHitTestVisible = false;
            var services = App.Services;
            await Task.Run(async () =>
            {
                using var scope = services.CreateScope();
                await catalog.SaveAsync(scope.ServiceProvider.GetRequiredService<ShesDbContext>(), draft);
            });
            args.Cancel = false;
        }
        catch (Exception)
        {
            message.Text = label("SaveFailed");
        }
        finally
        {
            form.IsHitTestVisible = true;
            deferral.Complete();
        }
    }
}
