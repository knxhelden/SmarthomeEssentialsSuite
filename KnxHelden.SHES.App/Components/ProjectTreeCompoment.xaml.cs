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

        private void OnTreeRightTapped(object sender, RightTappedRoutedEventArgs args)
        {
            for (var element = args.OriginalSource as DependencyObject;
                 element != null && element != ProjectTree;
                 element = VisualTreeHelper.GetParent(element))
            {
                if (element is not TreeViewItem item) continue;

                ProjectTree.SelectedItem = ProjectTree.ItemFromContainer(item);
                args.Handled = true;
                NodeMenu.ShowAt(ProjectTree, args.GetPosition(ProjectTree));
                return;
            }
        }

        private void InsertRow(object sender, RoutedEventArgs args)
        {
            if (sender is Button { DataContext: ProjectItemRow row }) ViewModel.InsertAfter(row);
        }

        private void RemoveRow(object sender, RoutedEventArgs args)
        {
            if (ViewModel.CanRemove && sender is Button { DataContext: ProjectItemRow row }) ViewModel.RemoveRow(row);
        }

        private void ResetAddError(ContentDialog sender, ContentDialogOpenedEventArgs args) =>
            AddError.Visibility = Visibility.Collapsed;

        private async void AddProjectItem(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            var deferral = args.GetDeferral();
            try
            {
                AddRows.IsEnabled = false;
                await ViewModel.AddProjectItemsAsync();
            }
            catch (Exception)
            {
                args.Cancel = true;
                AddError.Visibility = Visibility.Visible;
            }
            finally
            {
                AddRows.IsEnabled = true;
                deferral.Complete();
            }
        }

        public ProjectTreeCompoment()
        {
            ViewModel = App.Services.GetRequiredService<ProjectTreeComponentModel>();
            this.InitializeComponent();
        }

    }
}
