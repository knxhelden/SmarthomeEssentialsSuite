using KnxHelden.SHES.App.Services;
using System;
using CommunityToolkit.WinUI;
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
using KnxHelden.SHES.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace KnxHelden.SHES.App.Views
{
    public sealed class SettingsOptionConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            value == null ? string.Empty : ("Settings_" + value).GetLocalized() ?? string.Empty;

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    public sealed partial class SettingsView : Page
    {
        public SettingsViewModel ViewModel { get; }

        private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox { SelectedItem: AppLanguage language } &&
                language != ViewModel.Languages.Current && App.MainWindow is MainView window)
            {
                ViewModel.Languages.Select(language);
                window.RefreshLanguage();
            }
        }

        public SettingsView()
        {
            ViewModel = App.Services.GetRequiredService<SettingsViewModel>();
            this.InitializeComponent();
            InitializeCatalog();
        }
    }
}
