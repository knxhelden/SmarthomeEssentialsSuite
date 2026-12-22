using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Entities.Knx;

public enum FunctionStatus { Suggested, Draft, Confirmed, Rejected }

public class BuildingFunction : EntityBase
{
    public Guid ProjectId { get; set; }
    public Guid InstallationId { get; set; }
    public Guid? LocationId { get; set; }
    [Required] public string Name { get; set; }
    [Required] public string Kind { get; set; }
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
