#nullable enable
using KnxHelden.SHES.Models.Entities.Knx;

namespace KnxHelden.SHES.Data;

public sealed record ProductKey(string ManufacturerId, string OrderNumber)
{
    public static ProductKey? Create(string? manufacturerId, string? orderNumber) =>
        string.IsNullOrWhiteSpace(manufacturerId) || string.IsNullOrWhiteSpace(orderNumber)
            ? null : new(manufacturerId.Trim().ToUpperInvariant(), orderNumber.Trim());

    public static ProductKey? From(KnxParticipant participant, KnxProductInfo? product) =>
        product == null || product.ProjectId != participant.ProjectId
            ? null : Create(product.ManufacturerRefId, product.OrderNumber);
}
