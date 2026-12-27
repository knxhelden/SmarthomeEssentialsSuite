#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using KnxHelden.SHES.Models.Entities.Knx;

namespace KnxHelden.SHES.Data;

/// <summary>Exact ETS identity shared by manual learning and subsequent recognition.</summary>
public sealed record PersonalProductKey(string ManufacturerId, string OrderNumber, string Variant)
{
    private sealed record ProgramRef(string Id, string[] ApplicationIds);
    private sealed record CatalogRef(string? HardwareProgramId);

    public static PersonalProductKey? From(KnxParticipant participant, KnxProductInfo? product)
    {
        if (product == null || product.ProjectId != participant.ProjectId ||
            string.IsNullOrWhiteSpace(product.ManufacturerRefId) || string.IsNullOrWhiteSpace(product.OrderNumber) ||
            string.IsNullOrWhiteSpace(product.ExternalId) ||
            (participant.ProductRefId is { Length: > 0 } reference && reference != product.ExternalId))
            return null;

        try
        {
            var programs = Read<ProgramRef>(product.HardwareProgramsJson);
            var catalog = Read<CatalogRef>(product.CatalogItemsJson);
            if (programs == null || catalog == null || catalog.Any(c => c == null) ||
                programs.Any(p => p == null || string.IsNullOrWhiteSpace(p.Id) ||
                    p.ApplicationIds == null || p.ApplicationIds.Any(string.IsNullOrWhiteSpace))) return null;

            var apps = participant.ApplicationRefIds?.ToArray() ?? [];
            if (apps.Length == 0 && !string.IsNullOrWhiteSpace(participant.ApplicationRefId))
                apps = [participant.ApplicationRefId];
            if (apps.Any(string.IsNullOrWhiteSpace)) return null;
            var program = participant.HardwareProgramRefId;
            if (programs.Length > 0)
            {
                var candidates = programs.Where(p => (program == null || p.Id == program) &&
                    (p.ApplicationIds.Length == 0 || !apps.Except(p.ApplicationIds).Any())).ToArray();
                if (candidates.Length != 1) return null;
                program = candidates[0].Id;
                if (apps.Length == 0) apps = candidates[0].ApplicationIds;
            }
            else if (program == null)
            {
                var variants = catalog.Select(c => c.HardwareProgramId).OfType<string>().Distinct().ToArray();
                if (variants.Length > 1) return null;
                program = variants.SingleOrDefault();
            }

            // Versioned structured encoding preserves leading zeroes and avoids delimiter collisions.
            var variant = JsonSerializer.Serialize(new
            {
                Version = 1, Product = product.ExternalId, Hardware = product.HardwareRefId,
                HardwareVersion = product.HardwareVersion, Program = program,
                Applications = apps.Distinct().Order(StringComparer.Ordinal).ToArray()
            });
            return new(product.ManufacturerRefId.Trim().ToUpperInvariant(), product.OrderNumber.Trim(), variant);
        }
        catch (JsonException)
        {
            // Damaged metadata must not prevent a project-local decision.
            return null;
        }
    }

    private static T[]? Read<T>(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<T[]>(json);
}
