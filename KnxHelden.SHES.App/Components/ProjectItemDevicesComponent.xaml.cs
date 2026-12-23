using Microsoft.UI.Xaml.Controls;

namespace KnxHelden.SHES.App.Components;

public sealed partial class ProjectItemDevicesComponent : UserControl
{
    public event ItemClickEventHandler? DeviceClick;

    private void OnDeviceClick(object sender, ItemClickEventArgs args) => DeviceClick?.Invoke(this, args);

    public void ClearSelection() => DeviceList.SelectedItem = null;

    public ProjectItemDevicesComponent()
    {
        InitializeComponent();
    }
}
