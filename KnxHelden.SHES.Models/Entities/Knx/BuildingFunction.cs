using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Entities.Knx;

public enum FunctionStatus { Suggested, Draft, Confirmed, Rejected }

public class KnxFunctionType : EntityBase
{
    public Guid InstallationId { get; set; }
    [Required] public string ExternalId { get; set; }
    public string Name { get; set; }
}

public class BuildingFunction : EntityBase
{
    public Guid ProjectId { get; set; }
    public Guid InstallationId { get; set; }
    public Guid? LocationId { get; set; }
    [Required] public string Name { get; set; }
    [Required] public string Kind { get; set; }
    public string ExternalId { get; set; }
    public bool EtsInactive { get; set; }
    public Guid? FunctionTypeId { get; set; }
    public virtual KnxFunctionType FunctionType { get; set; }
    public string SuggestionKey { get; set; }
    public FunctionStatus Status { get; set; }
    public virtual ICollection<KnxSignalBinding> Bindings { get; set; } = [];
    public virtual ICollection<FunctionPort> Ports { get; set; } = [];
}

public class KnxSignalBinding : EntityBase
{
    public Guid FunctionId { get; set; }
    public Guid InstallationId { get; set; }
    [Required] public string Role { get; set; }
    public string EtsName { get; set; }
    public bool FromEts { get; set; }
    public bool EtsInactive { get; set; }
    public virtual KnxGroupAddress GroupAddress { get; set; }
    public Guid GroupAddressId { get; set; }
    public Guid? ComObjectId { get; set; }
    public Guid? DptId { get; set; }
    public bool IsTarget { get; set; }
    public bool AllowRead { get; set; }
}

public class FunctionPort : EntityBase
{
    public Guid FunctionId { get; set; }
    public Guid InstallationId { get; set; }
    public Guid ParticipantId { get; set; }
    public Guid? ChannelId { get; set; }
    [Required] public string Output { get; set; }
}
