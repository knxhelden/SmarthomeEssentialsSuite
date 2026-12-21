namespace KnxHelden.SHES.Knx;

public sealed record EtsInstallation(string Id, string? Name, string? DefaultLineId,
    IReadOnlyList<EtsArea> Areas, IReadOnlyList<EtsDevice> Devices, IReadOnlyList<EtsSpace> Spaces)
{
    public IReadOnlyList<EtsGroupRange> GroupRanges { get; init; } = [];
    public IReadOnlyList<EtsGroupAddress> GroupAddresses { get; init; } = [];
}

public sealed record EtsArea(int Number, string? Id, string? Name, string? Description,
    string? Comment, string? Puid, IReadOnlyList<EtsLine> Lines);

public sealed record EtsLine(int Number, string? Id, string? Name, string? Description,
    string? Comment, string? Puid, string? MediumId, string? Medium, string? DomainAddress,
    IReadOnlyList<EtsSegment> Segments);

public sealed record EtsSegment(int Number, string? Id, string? Name, string? Description,
    string? Comment, string? Puid, string? MediumId, string? Medium, string? DomainAddress);

public sealed record EtsAdditionalAddress(int? Number, string? Name, string? Description, string? Comment);
public sealed record EtsChannel(string Id, string? Name, string? Number);

public sealed record EtsApplication(string Id, string? Name, int? Number, int? Version,
    string? MaskVersion, string? ProgramType);

public sealed record EtsHardwareProgram(string Id, string? MediumTypes, IReadOnlyList<string> ApplicationIds);
public sealed record EtsCatalogItem(string Id, string? Name, string? Number,
    string? Description, string? HardwareProgramId);

public sealed record EtsHardware(string? Id, string? Name, string? SerialNumber, string? Version,
    double? BusCurrent, bool? IsCoupler, bool? IsPowerSupply, bool? IsAccessory,
    IReadOnlyList<EtsHardwareProgram> Programs);
