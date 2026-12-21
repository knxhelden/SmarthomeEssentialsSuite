using System;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Entities.Knx;

public class KnxSegment : EntityBase
{
    public Guid LineId { get; set; }
    public virtual KnxLine Line { get; set; }
    public int Number { get; set; }
    public string ExternalId { get; set; }
    public string Puid { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public string Comment { get; set; }
    public string MediumRefId { get; set; }
    public string Medium { get; set; }
    public string DomainAddress { get; set; }
}

public class KnxAdditionalAddress : EntityBase
{
    public Guid ParticipantId { get; set; }
    public virtual KnxParticipant Participant { get; set; }
    public int? Number { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public string Comment { get; set; }
}

// Project-local snapshot. A different export may carry different revisions of the same product.
public class KnxProductInfo : EntityBase
{
    public Guid ProjectId { get; set; }
    public virtual Project Project { get; set; }
    [Required] public string ExternalId { get; set; }
    public string Name { get; set; }
    public string OrderNumber { get; set; }
    public string ManufacturerRefId { get; set; }
    public string ManufacturerName { get; set; }
    public string HardwareRefId { get; set; }
    public string HardwareName { get; set; }
    public string HardwareSerialNumber { get; set; }
    public string HardwareVersion { get; set; }
    public double? BusCurrent { get; set; }
    public bool? IsRailMounted { get; set; }
    public double? WidthInMillimeter { get; set; }
    public bool? IsCoupler { get; set; }
    public bool? IsPowerSupply { get; set; }
    public bool? IsAccessory { get; set; }
    public string DefaultLanguage { get; set; }
    public string TranslationsJson { get; set; }
    public string CatalogItemsJson { get; set; }
    public string HardwareProgramsJson { get; set; }
}

public class KnxApplication : EntityBase
{
    public Guid ProjectId { get; set; }
    public virtual Project Project { get; set; }
    [Required] public string ExternalId { get; set; }
    public string Name { get; set; }
    public int? Number { get; set; }
    public int? Version { get; set; }
    public string MaskVersion { get; set; }
    public string ProgramType { get; set; }
}
