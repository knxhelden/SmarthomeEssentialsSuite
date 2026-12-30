using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Globalization;
using KnxHelden.SHES.App.Services;
﻿using CommunityToolkit.WinUI;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.App.Services.ThemeService;
using KnxHelden.SHES.App.ViewModels;
using KnxHelden.SHES.Controls.FormFieldService;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories;
using KnxHelden.SHES.Data.Repositories.Devices;
using KnxHelden.SHES.Data.Repositories.Manufacturers;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Services.Devices;
using KnxHelden.SHES.Services.Knx;
using KnxHelden.SHES.Services.Manufacturers;
using KnxHelden.SHES.Services.ProjectItems;
using KnxHelden.SHES.Services.Projects;
using KnxHelden.SHES.Services.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.IO;
using Microsoft.Data.Sqlite;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace KnxHelden.SHES.App
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private readonly ServiceProvider _provider;
        private readonly CancellationTokenSource catalogLifetime = new();
        private readonly IServiceScope _windowScope;

        public static IServiceProvider Services => ((App)Current)._windowScope.ServiceProvider;

        public static Window? MainWindow { get; private set; }

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            // Apply the override before XAML or a ResourceLoader resolves any strings.
            var languages = new LanguageService(Windows.Storage.ApplicationData.Current.LocalSettings.Values,
                Windows.System.UserProfile.GlobalizationPreferences.Languages.FirstOrDefault() ?? "en-US",
                tag =>
                {
                    Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = tag;
                    CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(tag);
                });
            this.InitializeComponent();
            _provider = ConfigureServices(languages);
            _windowScope = _provider.CreateScope();
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            var reviewCatalog = false;
            try
            {
                using var scope = _provider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ShesDbContext>();
                await db.Database.MigrateAsync();
                OfficialCatalog.Current.ImportManufacturers(db);
                var migration = new CatalogMigration(db);
                if (migration.Required)
                {
                    try
                    {
                        var preview = migration.Preview();
                        if (preview.All(p => p.Entry.Type != null) && new PersonalCatalog(db).HasManufacturers(preview.Select(p => p.Entry)))
                            migration.Apply(preview);
                        else reviewCatalog = true;
                    }
                    catch (UnresolvedManufacturerException) { reviewCatalog = true; }
                    catch (System.Text.Json.JsonException) { reviewCatalog = true; }
                }
            }
            catch (Exception ex)
            {
                MainWindow = new Window
                {
                    Title = "SHES",
                    Content = new Microsoft.UI.Xaml.Controls.TextBlock
                    {
                        Margin = new Thickness(24),
                        TextWrapping = TextWrapping.Wrap,
                        Text = $"{new ResourceLoader().GetString("Database_OpenError")}\n{ex.Message}"
                    }
                };
                MainWindow.Closed += OnWindowClosed;
                MainWindow.Activate();
                return;
            }

            MainWindow = new MainView() { Title = "AppDisplayName".GetLocalized() };
            if (reviewCatalog && MainWindow.Content is FrameworkElement root)
            {
                root.Loaded += async (_, _) =>
                {
                    var resources = new ResourceLoader();
                    await new Microsoft.UI.Xaml.Controls.ContentDialog
                    {
                        XamlRoot = root.XamlRoot,
                        Title = resources.GetString("Catalog_Preview"),
                        Content = resources.GetString("Catalog_ReviewRequired"),
                        CloseButtonText = "OK"
                    }.ShowAsync();
                };
            }
            MainWindow.Activate();

            MainWindow.Closed += OnWindowClosed;

            var updates = Services.GetRequiredService<CatalogUpdateService>();
            updates.Installed += () =>
            {
                using var scope = Services.CreateScope();
                OfficialCatalog.Current.ImportManufacturers(scope.ServiceProvider.GetRequiredService<ShesDbContext>());
            };
            _ = Task.Run(() => updates.RunAsync(catalogLifetime.Token));
            var suggestions = Services.GetRequiredService<ProductSuggestionService>();
            _ = Task.Run(() => suggestions.RunAsync(catalogLifetime.Token));

            // Load current theme from settings
            var themeService = App.Services.GetRequiredService<IThemeService>();
            await themeService.GetThemeAsync();
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            catalogLifetime.Cancel();
            _windowScope.Dispose();
            _provider.Dispose();
        }

        private static ServiceProvider ConfigureServices(LanguageService languages)
        {
            var services = new ServiceCollection();
            services.AddSingleton<CatalogUpdateService>();
            services.AddSingleton<ProductSuggestionService>();

            // Logging
            services.AddLogging(logging =>
            {
                logging.AddDebug();
            });

            // Database
            services.AddDbContext<ShesDbContext>(options =>
            {
                // Create database directory
                string userDocumentPath = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
                string shesDatabasePath = System.IO.Path.Combine(userDocumentPath, "SHES");
                Directory.CreateDirectory(shesDatabasePath);

                ShesDbContext.Configure(options, new SqliteConnectionStringBuilder
                {
                    DataSource = Path.Combine(shesDatabasePath, "shes.db")
                }.ToString());
            }, contextLifetime: ServiceLifetime.Transient, optionsLifetime: ServiceLifetime.Singleton);

            // Repositories
            services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
            services.AddScoped<IManufacturerRepository, ManufacturerRepository>();
            services.AddScoped<IProjectRepository, ProjectRepository>();
            services.AddScoped<IProjectItemRepository, ProjectItemRepository>();
            services.AddScoped<IDeviceRepository, DeviceRepository>();

            // Services
            services.AddScoped<IManufacturerService, ManufacturerService>();
            services.AddScoped<IProjectService, ProjectService>();
            services.AddScoped<IProjectItemService, ProjectItemService>();
            services.AddScoped<IDeviceService, DeviceService>();
            services.AddSingleton<KnxHelden.SHES.Knx.EtsProjectReader>();
            services.AddTransient<IKnxImportService, KnxImportService>();
            services.AddTransient<KnxDeviceTypeSuggestionService>();

            // View Models
            services.AddTransient<MainViewModel>();
            services.AddTransient<SettingsViewModel>();
            services.AddTransient<ProjectsViewModel>();
            services.AddTransient<MasterDataViewModel>();
            services.AddTransient<CompanyViewModel>();
            services.AddTransient<ManufacturerViewModel>();
            services.AddTransient<KnxHelden.SHES.Data.Repositories.GroupAddressRepository>();
            services.AddTransient<StructureViewModel>();
            services.AddTransient<ProjectTreeComponentModel>();
            services.AddTransient<ProjectItemCabinetComponentModel>();
            services.AddTransient<ProjectItemDetailsComponentModel>();


            services.AddSingleton(languages);
            services.AddTransient<ResourceLoader>();
            services.AddSingleton<ISettingService, SettingServicePackaged>();
            services.AddSingleton<IThemeService, ThemeService>();
            services.AddSingleton<IFormFieldService, FormFieldService>();

            return services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });
        }
    }
}
