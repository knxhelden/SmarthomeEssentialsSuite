using CommunityToolkit.Mvvm.Messaging;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.App.Messages;
using KnxHelden.SHES.Data.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.ApplicationModel.Resources;

namespace KnxHelden.SHES.App.Views;

public sealed partial class GroupAddressesView : Page
{
    private readonly GroupAddressRepository repository = App.Services.GetRequiredService<GroupAddressRepository>();
    private readonly ResourceLoader resources = App.Services.GetRequiredService<ResourceLoader>();
    private GroupAddressNode? selected;

    public GroupAddressesView()
    {
        InitializeComponent();
        var project = WeakReferenceMessenger.Default.Send<CurrentProjectRequestMessage>().Response;
        if (project != null) AddressTree.ItemsSource = repository.Load(project.Id);
    }

    private void SelectNode(TreeView sender, TreeViewSelectionChangedEventArgs args)
    {
        var details = GroupAddressDetails.FromSelection(args.AddedItems);
        Save();
        selected = details?.Node;
        Editor.Visibility = Tabs.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        Rows.ItemsSource = null;
        if (details == null) return;

        NameField.Text = details.Node.Name ?? "";
        DescriptionField.Text = details.Node.Description ?? "";
        Details.Header = resources.GetString(details.HeaderKey);
        Rows.ItemTemplate = (DataTemplate)Resources[details.Node.IsAddress ? "AssociationTemplate" : "GroupTemplate"];
        Rows.ItemsSource = details.Rows;
        Tabs.SelectedItem = Details;
    }

    private void SaveFields(object sender, RoutedEventArgs args) => Save();

    private void Save()
    {
        if (selected != null) repository.Save(selected, NameField.Text, DescriptionField.Text);
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        Save();
        base.OnNavigatingFrom(e);
    }
}
