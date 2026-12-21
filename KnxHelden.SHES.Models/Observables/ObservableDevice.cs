using KnxHelden.SHES.Models.Attributes;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Strings;
using KnxHelden.SHES.Shared.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace KnxHelden.SHES.Models.Observables
{
    public class ObservableDevice : ObservableBase<Device>
    {
        private readonly ObservableProjectItem _projectItem;

        #region --- Properties ---

        public ObservableProjectItem ProjectItem
        {
            get => _projectItem;
        }

        [Required(ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = nameof(ValidationMessages.Required))]
        public string Identifier
        {
            get => entity.Identifier;
            set => SetProperty(entity.Identifier, value, entity, (u, n) => u.Identifier = n, true);
        }

        public string OrderNumber
        {
            get => entity.OrderNumber;
            set => SetProperty(entity.OrderNumber, value, entity, (u, n) => u.OrderNumber = n);
        }

        public DeviceType Type
        {
            get => entity.Type;
            set => SetProperty(entity.Type, value, entity, (u, n) => u.Type = n);
        }

        public BusType BusType
        {
            get => entity.BusType;
            set
            {
                SetProperty(entity.BusType, value, entity, (u, n) => u.BusType = n);
                OnPropertyChanged(nameof(TypeIcon));
            }
        }

        public string PhysicalAddress => string.Join(", ", entity.KnxParticipants
            .Select(p => p.Address).Where(a => a.HasValue));

        public bool IsRailMounted
        {
            get => entity.IsRailMounted;
            set => SetProperty(entity.IsRailMounted, value, entity, (u, n) => u.IsRailMounted = n);
        }

        public float DivisionUnits
        {
            get => entity.DivisionUnits;
            set
            {
                SetProperty(entity.DivisionUnits, value, entity, (u, n) => u.DivisionUnits = n);
                OnPropertyChanged(nameof(TypeIcon));
            }
        }

        public string TypeIcon
        {
            get => this.BusType.GetEnumAttribute<BusTypeInfoAttribute>()?.Icon;
        }

        public string Location
        {
            get => entity.Parent?.Name ?? string.Empty;
        }

        public List<DeviceType> DeviceTypes
        {
            get => Enum.GetValues(typeof(DeviceType)).Cast<DeviceType>().ToList();
        }

        public ObservableManufacturer Manufacturer
        {
            get => entity.Manufacturer != null ? new ObservableManufacturer(entity.Manufacturer) : null;
            set
            {
                if (value != null)
                {
                    SetProperty(entity.Manufacturer, value.entity, entity, (d, v) => d.Manufacturer = v);
                }
            }
        }

        #endregion

        #region --- Constructors ---

        public ObservableDevice()
            : this(new Device())
        { }

        public ObservableDevice(Device device)
            : base(device)
        {
            _projectItem = new ObservableProjectItem(device);
        }

        #endregion
    }
}
