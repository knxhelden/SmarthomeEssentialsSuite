#nullable enable
using KnxHelden.SHES.Models.Enumerations;

namespace KnxHelden.SHES.Models.Entities.Knx;

public class PersonalProductRule
{
    public required string ManufacturerId { get; set; }
    public required string OrderNumber { get; set; }
    public required string Variant { get; set; }

    // A null type marks conflicting decisions and blocks automatic recognition.
    public DeviceType? Type { get; set; }
}
