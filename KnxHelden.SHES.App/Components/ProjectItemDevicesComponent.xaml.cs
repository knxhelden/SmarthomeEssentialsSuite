using KnxHelden.SHES.Models.Enumerations;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;

namespace KnxHelden.SHES.App.Components;

public sealed partial class ProjectItemDevicesComponent : UserControl
{
    private static readonly ResourceMap Strings = new ResourceManager().MainResourceMap.GetSubtree("Resources");

    public static string GetDeviceTypeLabel(DeviceType type)
    {
        var label = Strings.TryGetValue("ItemInfo_Device_" + type)?.ValueAsString;
        return string.IsNullOrWhiteSpace(label)
            ? Strings.GetValue("ItemInfo_Device_Unknown").ValueAsString
            : label;
    }

    public event ItemClickEventHandler? DeviceClick;

    private void OnDeviceClick(object sender, ItemClickEventArgs args) => DeviceClick?.Invoke(this, args);

    public void ClearSelection() => DeviceList.SelectedItem = null;

    public ProjectItemDevicesComponent()
    {
        InitializeComponent();
    }
}
