using CommunityToolkit.Mvvm.ComponentModel;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Services.Manufacturers;
using KnxHelden.SHES.Shared.Extensions;
using Microsoft.UI.Xaml;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System;
using System.Linq;
using KnxHelden.SHES.Models.Entities;

namespace KnxHelden.SHES.App.ViewModels
{
    public sealed class ManufacturerViewModel : ObservableRecipient
    {
        private IManufacturerService _manufacturerService;

        public ObservableCollection<ObservableManufacturer> Manufacturers { get; set; } = [];

        private ObservableManufacturer? selectedManufacturer;
        public ObservableManufacturer? SelectedManufacturer
        {
            get => selectedManufacturer;
            set
            {
                if (!SetProperty(ref selectedManufacturer, value)) return;
                Name = value?.Name ?? "";
                Aliases = string.Join(Environment.NewLine, value?.entity.Aliases ?? []);
                Invalid = false;
                OnPropertyChanged(nameof(IsManufacturerSelected));
            }
        }

        public bool IsManufacturerSelected => selectedManufacturer != null;

        #region --- Constructor ---

        public ManufacturerViewModel(IManufacturerService manufacturerService)
        {
            _manufacturerService = manufacturerService;
        }

        #endregion

        #region --- Events ---

        public async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadManufacturersAsync();
        }

        private string name = "", aliases = "";
        private bool invalid;
        public string Name { get => name; set => SetProperty(ref name, value); }
        public string Aliases { get => aliases; set => SetProperty(ref aliases, value); }
        public bool Invalid { get => invalid; set => SetProperty(ref invalid, value); }

        public async void Save(object sender, RoutedEventArgs args)
        {
            if (SelectedManufacturer is not { } current) return;
            var directory = new ManufacturerDirectory(Manufacturers.Select(m => m.entity));
            var canonical = ManufacturerDirectory.Normalize(Name);
            var alternatives = Aliases.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(ManufacturerDirectory.Normalize)
                .Where(a => !StringComparer.OrdinalIgnoreCase.Equals(a, canonical))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Invalid = !directory.CanUse(current.Id, canonical) || alternatives.Any(a => !directory.CanUse(current.Id, a));
            if (Invalid) return;

            var updated = new ObservableManufacturer(new Manufacturer
            {
                Id = current.Id, KnxRefId = current.entity.KnxRefId, Name = canonical, Aliases = alternatives
            });
            var saved = await _manufacturerService.UpdateAsync(updated);
            if (saved)
            {
                current.Name = canonical;
                current.entity.Aliases = alternatives;
            }
            if (current != SelectedManufacturer) return;
            Invalid = !saved;
            if (saved)
            {
                Name = canonical;
                Aliases = string.Join(Environment.NewLine, alternatives);
            }
        }

        #endregion

        #region --- Methods ---

        private async Task LoadManufacturersAsync()
        {
            var manufacturers = await this._manufacturerService.GetAllAsync();
            Manufacturers.Clear();
            Manufacturers.AddRange(manufacturers);

            this.OnPropertyChanged(nameof(Manufacturers));
        }

        #endregion
    }
}
