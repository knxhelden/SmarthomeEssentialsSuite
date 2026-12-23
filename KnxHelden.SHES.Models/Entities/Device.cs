using KnxHelden.SHES.Models.Entities.Knx;
using System.Collections.Generic;
﻿using KnxHelden.SHES.Models.Attributes;
using KnxHelden.SHES.Models.Enumerations;
using System;

namespace KnxHelden.SHES.Models.Entities
{
    [ProjectItemInfo("Gerät", "\U000F0C9D")]
    public class Device : ProjectItem
    {
        public string Identifier { get; set; }

        public string OrderNumber { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string ApplicationName { get; set; }

        public DeviceType Type { get; set; }

        // Null until reviewed, including legacy devices. NoMatch requires an actual recognition run.
        public DeviceTypeSource? TypeSource { get; set; }
        public DeviceTypeConfidence? TypeConfidence { get; set; }
        public DeviceTypeStatus? TypeStatus { get; set; }

        public BusType BusType { get; set; }

        public virtual ICollection<KnxParticipant> KnxParticipants { get; set; } = [];

        // Read-only legacy evidence for unresolved addresses.
        public int? KnxTopologyArea { get; private set; }

        public int? KnxTopologyLine { get; private set; }

        public int? KnxTopologyAddress { get; private set; }

        public bool IsRailMounted { get; set; }

        public float DivisionUnits { get; set; }

        public Guid? ManufacturerId { get; set; }

        public virtual Manufacturer Manufacturer { get; set; }
    }
}
