using KnxHelden.SHES.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace KnxHelden.SHES.App.Views
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class StructureView : Page
    {
        public StructureViewModel ViewModel { get; }

        public StructureView()
        {
            ViewModel = App.Services.GetRequiredService<StructureViewModel>();
            this.InitializeComponent();
            ViewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(StructureViewModel.Selection))
                    UpdateTabs();
            };
            UpdateTabs();
        }

        private void UpdateTabs()
        {
            var selection = ViewModel.Selection;
            var hasDevices = selection.Devices.Count > 0;
            DevicesTab.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;
            CabinetTab.Visibility = selection.ShowCabinet ? Visibility.Visible : Visibility.Collapsed;
            Tabs.Visibility = hasDevices || selection.ShowCabinet ? Visibility.Visible : Visibility.Collapsed;
            Tabs.SelectedItem = hasDevices ? DevicesTab : selection.ShowCabinet ? CabinetTab : null;
        }
    }
}
