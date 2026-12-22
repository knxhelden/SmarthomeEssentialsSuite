using CommunityToolkit.Mvvm.Messaging;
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
        Save();
        selected = sender.SelectedItem as GroupAddressNode;
        Editor.Visibility = Tabs.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        Rows.ItemsSource = null;
        if (selected == null) return;

        NameField.Text = selected.Name ?? "";
        DescriptionField.Text = selected.Description ?? "";
        var showMiddle = selected.IsMainGroup && !selected.Children.Exists(c => c.IsAddress);
        Details.Header = resources.GetString(selected.IsAddress ? "GroupAddresses_Associations" :
            showMiddle ? "GroupAddresses_Middle" : "AppNavigation_GroupAddresses/Content");
        Rows.DisplayMemberPath = selected.IsAddress ? "" : nameof(GroupAddressNode.Label);
        Rows.ItemsSource = selected.IsAddress ? selected.Associations :
            selected.IsMainGroup ? selected.Children : selected.GroupAddresses;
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
