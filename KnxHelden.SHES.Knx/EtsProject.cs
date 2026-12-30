namespace KnxHelden.SHES.Knx;

public sealed record EtsImportOptions(bool ImportStructure = true, bool ImportDevices = true)
{
    public IProgress<int>? Progress { get; init; }
}

public sealed record EtsProject(
    string Id, string Name, int SchemaVersion,
    IReadOnlyList<EtsSpace> Spaces, IReadOnlyList<EtsDevice> Devices,
    IReadOnlyList<EtsProduct> Products, IReadOnlyList<EtsWarning> Warnings)
{
    public bool FullImport { get; init; } = true;
    public string? ProjectNumber { get; init; }
    public string? GroupAddressStyle { get; init; }
    public IReadOnlyList<EtsInstallation> Installations { get; init; } = [];
    public IReadOnlyList<EtsApplication> Applications { get; init; } = [];
}

public enum SpaceKind { Building, BuildingPart, Floor, Room, Corridor, Stair, Cabinet, Other }

public sealed record EtsSpace(string? Id, SpaceKind Kind, string Name,
    IReadOnlyList<EtsSpace> Children, IReadOnlyList<string> DeviceIds)
{
    public IReadOnlyList<EtsFunction> Functions { get; init; } = [];
}

public sealed record EtsFunctionType(string Id, string? Name);
public sealed record EtsFunction(string Id, string Name, EtsFunctionType? Type,
    IReadOnlyList<EtsFunctionBinding> Bindings);
public sealed record EtsFunctionBinding(string GroupAddressId, string Role, string? Name);

public sealed record EtsProduct(string Id, string? Name, string? OrderNumber)
{
    public string? ManufacturerId { get; init; }
    public string? ManufacturerName { get; init; }
    public EtsHardware? Hardware { get; init; }
    public bool? IsRailMounted { get; init; }
    public double? WidthInMillimeter { get; init; }
    public string? DefaultLanguage { get; init; }
    public IReadOnlyList<EtsCatalogItem> CatalogItems { get; init; } = [];
    public IReadOnlyDictionary<string, string> Translations { get; init; } = new Dictionary<string, string>();
}

public sealed record EtsDevice(string Id, string Name, string? Comment, string? Description,
    string? ProductId, string? OrderNumber, int? Area, int? Line, int? Number)
{
    public IReadOnlyList<EtsComObject> Objects { get; init; } = [];
    public string? SourceAddress { get; init; }
    public int? Segment { get; init; }
    public string? Puid { get; init; }
    public string? SerialNumber { get; init; }
    public string? UniqueId { get; init; }
    public string? HardwareProgramId { get; init; }
    public IReadOnlyList<string> ApplicationIds { get; init; } = [];
    public string? InstallationHints { get; init; }
    public string? CompletionStatus { get; init; }
    public string? LastModified { get; init; }
    public string? LastDownload { get; init; }
    public bool? IndividualAddressLoaded { get; init; }
    public bool? ApplicationProgramLoaded { get; init; }
    public bool? ParametersLoaded { get; init; }
    public IReadOnlyList<EtsAdditionalAddress> AdditionalAddresses { get; init; } = [];
    public IReadOnlyList<EtsChannel> Channels { get; init; } = [];
}

public enum EtsWarningCode
{
    UnknownSpace, MissingDevice, MultipleLocations, MissingProduct, IncompleteAddress, InvalidAddress,
    MissingManufacturer, MissingApplication, MissingHardwareProgram, InvalidValue, UnknownMedium,
    MissingObject, MissingGroupAddress, InvalidDatapointType, AmbiguousManufacturer
}

public sealed record EtsWarning(EtsWarningCode Code, string? Reference);

public enum EtsError
{
    InvalidArchive, InvalidXml, InvalidProject, UnsupportedSchema, MultipleProjects,
    PasswordRequired, ProtectedArchive, DuplicateAddress, LimitExceeded
}

public sealed class EtsImportException(EtsError error) : Exception(error.ToString())
{
    public EtsError Error { get; } = error;
}
