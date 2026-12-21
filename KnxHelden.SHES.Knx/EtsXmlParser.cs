using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

internal sealed class EtsXmlParser(XNamespace ns, int version, EtsImportOptions options, CancellationToken cancellation)
{
    private XElement? metadata;
    private XElement? structure;
    private string? folder;
    private readonly Dictionary<string, EtsProduct> products = new();
    private readonly Dictionary<string, EtsDevice> devices = new();
    private readonly HashSet<string> located = [];
    private readonly List<EtsWarning> warnings = [];

    internal void ReadDocument(string path, XElement root)
    {
        if (root.Name != ns + "KNX") throw new EtsImportException(EtsError.UnsupportedSchema);
        var parts = path.Split('/');
        if (parts.Length == 2)
        {
            folder ??= parts[0];
            if (folder != parts[0]) throw new EtsImportException(EtsError.MultipleProjects);
        }
        if (parts[^1].Equals("project.xml", StringComparison.OrdinalIgnoreCase))
        {
            if (metadata != null) throw new EtsImportException(EtsError.MultipleProjects);
            metadata = root;
        }
        else
        {
            if (structure != null) throw new EtsImportException(EtsError.MultipleProjects);
            structure = root;
        }
    }

    internal void ReadProducts(XElement root)
    {
        if (root.Name != ns + "KNX") throw new EtsImportException(EtsError.UnsupportedSchema);
        foreach (var hardware in root.Descendants(ns + "Hardware"))
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (var product in hardware.Elements(ns + "Products").Elements(ns + "Product"))
            {
                var id = Required(product, "Id");
                products[id] = new(id, Text(product, "Text") ?? Text(product, "Name") ?? Text(hardware, "Name"),
                    Text(product, "OrderNumber"));
            }
        }
    }

    internal EtsProject Resolve()
    {
        var projects = metadata?.Elements(ns + "Project").Take(2).ToArray();
        if (projects is not { Length: 1 })
            throw new EtsImportException(projects?.Length > 1 ? EtsError.MultipleProjects : EtsError.InvalidProject);
        var id = Required(projects[0], "Id");
        var name = Required(projects[0].Element(ns + "ProjectInformation"), "Name");
        if (structure == null && (options.ImportDevices || options.ImportStructure))
            throw new EtsImportException(EtsError.InvalidProject);

        var spaces = new List<EtsSpace>();
        if (structure != null)
        {
            if (structure.Elements(ns + "Project").Skip(1).Any())
                throw new EtsImportException(EtsError.MultipleProjects);
            var owner = structure.Element(ns + "Project");
            if (owner == null && !structure.Descendants(ns + "Topology").Any() &&
                !structure.Descendants(ns + "Locations").Any())
                throw new EtsImportException(EtsError.InvalidProject);
            if (Text(owner, "Id") is string source && source != id)
                throw new EtsImportException(EtsError.MultipleProjects);
            if (structure.Descendants(ns + "Installation").Skip(1).Any())
                throw new EtsImportException(EtsError.MultipleProjects);

            if (options.ImportDevices) ReadDevices(structure);
            if (options.ImportStructure)
                foreach (var space in structure.Descendants(ns + "Locations").Elements(ns + "Space"))
                    spaces.Add(ReadSpace(space, 1));
        }
        cancellation.ThrowIfCancellationRequested();
        return new(id, name, version, spaces.AsReadOnly(), devices.Values.ToList().AsReadOnly(),
            products.Values.ToList().AsReadOnly(), warnings.AsReadOnly());
    }

    private void ReadDevices(XElement root)
    {
        var addresses = new HashSet<(int, int, int)>();
        foreach (var node in root.Descendants(ns + "Topology").Descendants(ns + "DeviceInstance"))
        {
            cancellation.ThrowIfCancellationRequested();
            var id = Required(node, "Id");
            var productId = Text(node, "ProductRefId");
            products.TryGetValue(productId ?? "", out var product);
            if (productId != null && product == null) warnings.Add(new(EtsWarningCode.MissingProduct, productId));

            var area = Number(node.Ancestors(ns + "Area").FirstOrDefault());
            var line = Number(node.Ancestors(ns + "Line").FirstOrDefault());
            var number = Number(node);
            if (area is < 0 or > 15 || line is < 0 or > 15 || number is < 0 or > 255)
                warnings.Add(new(EtsWarningCode.InvalidAddress, id));
            else if (area == null || line == null || number == null)
                warnings.Add(new(EtsWarningCode.IncompleteAddress, id));
            else if (!addresses.Add((area.Value, line.Value, number.Value)))
                throw new EtsImportException(EtsError.DuplicateAddress);

            if (!devices.TryAdd(id, new(id, Text(node, "Name") ?? product?.Name ?? id,
                Text(node, "Comment"), Text(node, "Description"), productId, product?.OrderNumber,
                area, line, number)))
                throw new EtsImportException(EtsError.InvalidProject);
        }
    }

    private EtsSpace ReadSpace(XElement space, int depth)
    {
        cancellation.ThrowIfCancellationRequested();
        if (depth > 128) throw new EtsImportException(EtsError.LimitExceeded);
        var id = Text(space, "Id");
        var type = Text(space, "Type");
        var kind = type switch
        {
            "Building" => SpaceKind.Building,
            "BuildingPart" or null => SpaceKind.BuildingPart,
            "Floor" => SpaceKind.Floor,
            "Room" => SpaceKind.Room,
            "Corridor" => SpaceKind.Corridor,
            "Stair" or "Stairway" => SpaceKind.Stair,
            "DistributionBoard" => SpaceKind.Cabinet,
            _ => SpaceKind.Other
        };
        if (kind == SpaceKind.Other) warnings.Add(new(EtsWarningCode.UnknownSpace, id ?? type));
        var refs = new List<string>();
        if (options.ImportDevices)
        {
            foreach (var reference in space.Elements(ns + "DeviceInstanceRef"))
            {
                var key = Text(reference, "RefId");
                if (key == null || !devices.ContainsKey(key)) warnings.Add(new(EtsWarningCode.MissingDevice, key));
                else if (!located.Add(key)) warnings.Add(new(EtsWarningCode.MultipleLocations, key));
                else refs.Add(key);
            }
        }

        return new(id, kind, Text(space, "Name") ?? id ?? type ?? "Space",
            space.Elements(ns + "Space").Select(child => ReadSpace(child, depth + 1)).ToList().AsReadOnly(), refs.AsReadOnly());
    }

    private static string? Text(XElement? node, string key) =>
        node?.Attribute(key)?.Value.Trim() is { Length: > 0 } text ? text : null;

    private static string Required(XElement? node, string key) =>
        Text(node, key) ?? throw new EtsImportException(EtsError.InvalidProject);

    private static int? Number(XElement? node) =>
        int.TryParse(Text(node, "Address"), out var number) ? number : null;
}
