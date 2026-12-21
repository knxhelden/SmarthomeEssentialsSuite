using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using KnxHelden.SHES.App.ComponentModels;
using Microsoft.Extensions.DependencyInjection;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace KnxHelden.SHES.App.Components
{
    public sealed partial class ProjectTreeCompoment : UserControl
    {
        public ProjectTreeComponentModel ViewModel { get; }

        public ProjectTreeCompoment()
        {
            ViewModel = App.Services.GetRequiredService<ProjectTreeComponentModel>();
            this.InitializeComponent();
        }

        private void UserControl_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ProjectTreeScrollViewer.Height = e.NewSize.Height - 50;
        }
    }
}
