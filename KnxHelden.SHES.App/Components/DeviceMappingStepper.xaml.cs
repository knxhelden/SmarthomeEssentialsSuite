using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace KnxHelden.SHES.App.Components;

public enum MappingStep { Preparation, Detection, Review }

public sealed partial class DeviceMappingStepper : UserControl
{
    public DeviceMappingStepper() => InitializeComponent();

    public void ShowStep(MappingStep step) => VisualStateManager.GoToState(this, step.ToString(), true);
}
