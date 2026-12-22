using System.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KnxHelden.SHES.Models.Entities.Knx;

public class KnxInstallation : EntityBase
{
    public Guid ProjectId { get; set; }
    public virtual Project Project { get; set; }
    [Required] public string Name { get; set; }
    public string ExternalId { get; set; }
    public string DefaultLineRefId { get; set; }
    public GroupAddressStyle AddressStyle { get; set; }
    public virtual ICollection<BuildingFunction> Functions { get; set; } = [];
    public virtual ICollection<KnxFunctionType> FunctionTypes { get; set; } = [];
    public virtual ICollection<KnxArea> Areas { get; set; } = [];
    public virtual ICollection<KnxParticipant> Participants { get; set; } = [];
    public virtual ICollection<KnxGroupAddress> GroupAddresses { get; set; } = [];
    public virtual ICollection<KnxGroupRange> GroupRanges { get; set; } = [];

    // Build the topology of a new installation before attaching it to EF.
    public KnxParticipant AddParticipant(Device device, int? area, int? line, int? number)
    {
        if (device.ProjectId != ProjectId)
            throw new ArgumentException("Gerät und Installation gehören zu verschiedenen Projekten.", nameof(device));

        KnxLine target = null;
        if (area is >= 0 and <= 15 && line is >= 0 and <= 15)
        {
            var parent = Areas.SingleOrDefault(a => a.Number == area);
            if (parent == null)
            {
                parent = new KnxArea { Number = area.Value, InstallationId = Id };
                Areas.Add(parent);
            }
            target = parent.Lines.SingleOrDefault(l => l.Number == line);
            if (target == null)
            {
                target = new KnxLine { Number = line.Value, Area = parent, AreaId = parent.Id, InstallationId = Id };
                parent.Lines.Add(target);
            }
        }

        var issue = area is < 0 or > 15 || line is < 0 or > 15 || number is < 0 or > 255
            ? KnxAddressIssue.Invalid
            : target == null || number == null ? KnxAddressIssue.Incomplete : KnxAddressIssue.None;
        if (issue == KnxAddressIssue.None && Participants.Any(p => p.LineId == target.Id && p.Number == number))
            throw new InvalidOperationException($"Doppelte KNX-Adresse {area}.{line}.{number}.");

        var participant = new KnxParticipant
        {
            ProjectId = ProjectId, InstallationId = Id, Device = device, DeviceId = device.Id,
            Line = target, LineId = target?.Id, AddressIssue = issue,
            Number = issue == KnxAddressIssue.None ? number : null
        };
        Participants.Add(participant);
        device.KnxParticipants.Add(participant);
        return participant;
    }
}

public class KnxArea : EntityBase
{
    public string ExternalId { get; set; }
    public string Puid { get; set; }
    public string Description { get; set; }
    public string Comment { get; set; }
    public Guid InstallationId { get; set; }
    public virtual KnxInstallation Installation { get; set; }
    public int Number { get; set; }
    public string Name { get; set; }
    public virtual ICollection<KnxLine> Lines { get; set; } = [];
}

public class KnxLine : EntityBase
{
    public string ExternalId { get; set; }
    public string Puid { get; set; }
    public string Description { get; set; }
    public string Comment { get; set; }
    public string MediumRefId { get; set; }
    public string DomainAddress { get; set; }
    public virtual ICollection<KnxSegment> Segments { get; set; } = [];
    public Guid InstallationId { get; set; }
    public Guid AreaId { get; set; }
    public virtual KnxArea Area { get; set; }
    public int Number { get; set; }
    public string Name { get; set; }
    public string Medium { get; set; }
}

public enum KnxAddressIssue { None, Incomplete, Invalid, Duplicate }

public class KnxParticipant : EntityBase
{
    public Guid ProjectId { get; set; }
    public Guid InstallationId { get; set; }
    public virtual KnxInstallation Installation { get; set; }
    public Guid DeviceId { get; set; }
    public virtual Device Device { get; set; }
    public Guid? LineId { get; set; }
    public virtual KnxLine Line { get; set; }
    public int? Number { get; set; }
    public KnxAddressIssue AddressIssue { get; set; }
    public string ExternalId { get; set; }
    public string ProductRefId { get; set; }
    public Guid? SegmentId { get; set; }
    public virtual KnxSegment Segment { get; set; }
    public Guid? ProductId { get; set; }
    public virtual KnxProductInfo Product { get; set; }
    public string Puid { get; set; }
    public string SerialNumber { get; set; }
    public string UniqueId { get; set; }
    public string HardwareProgramRefId { get; set; }
    public List<string> ApplicationRefIds { get; set; } = [];
    public string InstallationHints { get; set; }
    public string CompletionStatus { get; set; }
    public string LastModified { get; set; }
    public string LastDownload { get; set; }
    public bool? IndividualAddressLoaded { get; set; }
    public bool? ApplicationProgramLoaded { get; set; }
    public bool? ParametersLoaded { get; set; }
    public virtual ICollection<KnxAdditionalAddress> AdditionalAddresses { get; set; } = [];
    public string ApplicationRefId { get; set; }
    public virtual ICollection<KnxChannel> Channels { get; set; } = [];
    public virtual ICollection<KnxComObject> Objects { get; set; } = [];

    [NotMapped]
    public KnxIndividualAddress? Address => Line?.Area is { } area && Number is int number
        ? new KnxIndividualAddress(area.Number, Line.Number, number) : null;
}

public class KnxChannel : EntityBase
{
    public string Number { get; set; }
    public Guid InstallationId { get; set; }
    public Guid ParticipantId { get; set; }
    public virtual KnxParticipant Participant { get; set; }
    public string ExternalId { get; set; }
    public string Name { get; set; }
}

public class KnxComObject : EntityBase
{
    public Guid InstallationId { get; set; }
    public Guid ParticipantId { get; set; }
    public virtual KnxParticipant Participant { get; set; }
    public Guid? ChannelId { get; set; }
    public virtual KnxChannel Channel { get; set; }
    public string ExternalId { get; set; }
    public int Number { get; set; }
    public string Name { get; set; }
    public string FunctionText { get; set; }
    public int? BitLength { get; set; }
    public bool? Communication { get; set; }
    public bool? Read { get; set; }
    public bool? Write { get; set; }
    public bool? Transmit { get; set; }
    public bool? Update { get; set; }
    public bool? ReadOnInit { get; set; }
    public virtual ICollection<KnxDpt> DatapointTypes { get; set; } = [];
    public virtual ICollection<KnxAssociation> Associations { get; set; } = [];
}

public class KnxGroupRange : EntityBase
{
    public Guid InstallationId { get; set; }
    public virtual KnxInstallation Installation { get; set; }
    public Guid? ParentId { get; set; }
    public virtual KnxGroupRange Parent { get; set; }
    public virtual ICollection<KnxGroupRange> Children { get; set; } = [];
    public string Name { get; set; }
    public string Description { get; set; }
    public string ExternalId { get; set; }
    public int SortOrder { get; set; }
    public int? Start { get; set; }
    public int? End { get; set; }
}

public class KnxGroupAddress : EntityBase
{
    public Guid InstallationId { get; set; }
    public virtual KnxInstallation Installation { get; set; }
    public Guid? RangeId { get; set; }
    public virtual KnxGroupRange Range { get; set; }
    public KnxGroupAddressValue Address { get; set; }
    public string ExternalId { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public virtual ICollection<KnxDpt> DatapointTypes { get; set; } = [];
    public virtual ICollection<KnxAssociation> Associations { get; set; } = [];
}

public class KnxAssociation
{
    public Guid InstallationId { get; set; }
    public Guid ComObjectId { get; set; }
    public virtual KnxComObject ComObject { get; set; }
    public Guid GroupAddressId { get; set; }
    public virtual KnxGroupAddress GroupAddress { get; set; }
    public int SortOrder { get; set; }
    public bool? IsSending { get; set; }
}

// Shared catalog. An unknown subtype is distinct from an explicit subtype zero.
public class KnxDpt : EntityBase
{
    public int Main { get; set; }
    public int? Sub { get; set; }
    public string Name { get; set; }
    public int? BitLength { get; set; }

    [NotMapped]
    public KnxDptId Code
    {
        get => new(Main, Sub);
        set => (Main, Sub) = (value.Main, value.Sub);
    }
}
