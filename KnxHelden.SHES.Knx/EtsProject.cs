namespace KnxHelden.SHES.Knx;

public sealed record EtsImportOptions(bool ImportStructure = true, bool ImportDevices = true);

public sealed record EtsProject(
    string Id, string Name, int SchemaVersion,
    IReadOnlyList<EtsSpace> Spaces, IReadOnlyList<EtsDevice> Devices,
    IReadOnlyList<EtsProduct> Products, IReadOnlyList<EtsWarning> Warnings);

public enum SpaceKind { Building, BuildingPart, Floor, Room, Corridor, Stair, Cabinet, Other }

public sealed record EtsSpace(string? Id, SpaceKind Kind, string Name,
    IReadOnlyList<EtsSpace> Children, IReadOnlyList<string> DeviceIds);

public sealed record EtsProduct(string Id, string? Name, string? OrderNumber);

public sealed record EtsDevice(string Id, string Name, string? Comment, string? Description,
    string? ProductId, string? OrderNumber, int? Area, int? Line, int? Number);

public enum EtsWarningCode
{
    UnknownSpace, MissingDevice, MultipleLocations, MissingProduct, IncompleteAddress, InvalidAddress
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
