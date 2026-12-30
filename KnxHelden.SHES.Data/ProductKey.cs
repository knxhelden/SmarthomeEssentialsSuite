#nullable enable
using System;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;

namespace KnxHelden.SHES.Data;

public sealed record ProductKey(string ManufacturerName, string OrderNumber)
{
    public static ProductKey? Create(string? manufacturerName, string? orderNumber)
    {
        var name = ManufacturerDirectory.Normalize(manufacturerName);
        return name.Length == 0 || Guid.TryParse(name, out _) || string.IsNullOrWhiteSpace(orderNumber)
            ? null : new(name, orderNumber.Trim());
    }

    public bool Equals(ProductKey? other) => other != null && OrderNumber == other.OrderNumber &&
        StringComparer.OrdinalIgnoreCase.Equals(ManufacturerName, other.ManufacturerName);

    public override int GetHashCode() => HashCode.Combine(
        StringComparer.OrdinalIgnoreCase.GetHashCode(ManufacturerName), OrderNumber);

    public static ProductKey? From(KnxParticipant participant, KnxProductInfo? product) =>
        product == null || product.ProjectId != participant.ProjectId
            ? null : Create(product.ManufacturerName, product.OrderNumber);
}
