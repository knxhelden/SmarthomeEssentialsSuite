#nullable enable
using KnxHelden.SHES.Models.Entities.Knx;

namespace KnxHelden.SHES.Data;

public sealed record PersonalProductKey(string ManufacturerId, string OrderNumber)
{
    public static PersonalProductKey? From(KnxParticipant participant, KnxProductInfo? product)
    {
        if (product == null || product.ProjectId != participant.ProjectId ||
            string.IsNullOrWhiteSpace(product.ManufacturerRefId) || string.IsNullOrWhiteSpace(product.OrderNumber))
            return null;

        return new(product.ManufacturerRefId.Trim().ToUpperInvariant(), product.OrderNumber.Trim());
    }
}
