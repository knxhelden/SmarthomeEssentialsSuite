#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace KnxHelden.SHES.Models.Entities;

public enum ManufacturerMatch { Missing, Ambiguous, Existing, Created }

public sealed class ManufacturerDirectory
{
    // A null value reserves an ambiguous name without picking a winner.
    private readonly Dictionary<string, Manufacturer?> names = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> created = [];

    public ManufacturerDirectory(IEnumerable<Manufacturer> manufacturers)
    {
        foreach (var manufacturer in manufacturers)
        foreach (var value in manufacturer.Aliases.Prepend(manufacturer.Name))
        {
            var name = Normalize(value);
            if (name.Length == 0) continue;
            if (!names.TryAdd(name, manufacturer) && names[name]?.Id != manufacturer.Id)
                names[name] = null;
        }
    }

    public static string Normalize(string? value)
    {
        var name = Regex.Replace(value ?? "", @"\s+", " ").Trim();
        return Regex.IsMatch(name, @"^M-[0-9a-fA-F]{4}$", RegexOptions.IgnoreCase) ? "" : name;
    }

    public ManufacturerMatch Lookup(string? value, out Manufacturer? manufacturer)
    {
        if (!names.TryGetValue(Normalize(value), out manufacturer)) return ManufacturerMatch.Missing;
        return manufacturer == null ? ManufacturerMatch.Ambiguous : ManufacturerMatch.Existing;
    }

    public ManufacturerMatch Resolve(string? value, out Manufacturer? manufacturer)
    {
        var name = Normalize(value);
        manufacturer = null;
        if (name.Length == 0) return ManufacturerMatch.Missing;
        if (!names.TryGetValue(name, out manufacturer))
        {
            manufacturer = new Manufacturer { Name = name };
            names.Add(name, manufacturer);
            created.Add(manufacturer.Id);
        }
        if (manufacturer == null) return ManufacturerMatch.Ambiguous;
        return created.Contains(manufacturer.Id) ? ManufacturerMatch.Created : ManufacturerMatch.Existing;
    }

    public Manufacturer? Find(string? value) => names.GetValueOrDefault(Normalize(value));

    public bool CanUse(Guid owner, string value)
    {
        var name = Normalize(value);
        return name.Length > 0 && (!names.TryGetValue(name, out var match) || match?.Id == owner);
    }
}
