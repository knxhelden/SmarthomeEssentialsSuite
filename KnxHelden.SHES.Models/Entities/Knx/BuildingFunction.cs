using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Entities.Knx;

public enum FunctionStatus { Suggested, Draft, Confirmed, Rejected }

// ETS master data FunctionType numbers. 2–5 are deprecated.
public enum StandardFunctionType
{
    Custom = 0,
    LightSwitching = 1,
    LightDimming = 6,
    SunProtection = 7,
    HeatingSwitching = 8,
    HeatingContinuous = 9,
    SocketSwitching = 10
}

public class KnxFunctionType : EntityBase
{
    public Guid InstallationId { get; set; }
    [Required] public string ExternalId { get; set; }
    public string Name { get; set; }
}

public class BuildingFunction : EntityBase
{
    public static string EtsTypeId(StandardFunctionType type) =>
        Enum.IsDefined(type) ? $"FT-{(int)type}" : throw new ArgumentOutOfRangeException(nameof(type));

    public static StandardFunctionType ResolveType(string kind, string externalId)
    {
        foreach (var value in Enum.GetValues<StandardFunctionType>())
            if (kind == value.ToString()) return value;

        var id = externalId ?? kind;
        return id switch
        {
            "FT-2" => StandardFunctionType.LightDimming,
            "FT-3" => StandardFunctionType.SunProtection,
            // Both legacy heating types specify a percentage (DPST-5-1).
            "FT-4" or "FT-5" => StandardFunctionType.HeatingContinuous,
            _ => Array.Find(Enum.GetValues<StandardFunctionType>(),
                value => id == EtsTypeId(value) || id == value.ToString())
        };
    }

    public void AssignType(KnxFunctionType type)
    {
        if (type != null && type.InstallationId != InstallationId)
            throw new ArgumentException("Function type belongs to another installation.", nameof(type));
        FunctionType = type;
        FunctionTypeId = type?.Id;
        Kind = ResolveType(null, type?.ExternalId).ToString();
    }

    public Guid ProjectId { get; set; }
    public Guid InstallationId { get; set; }
    public Guid? LocationId { get; set; }
    [Required] public string Name { get; set; }
    public string Description { get; set; }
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
