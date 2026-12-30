using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

internal sealed partial class EtsXmlParser(XNamespace ns, int version, EtsImportOptions options, CancellationToken cancellation)
{
    private XElement? metadata;
    private readonly SortedDictionary<string, XElement> structures = new();
    private string? folder;
    private readonly Dictionary<string, EtsProduct> products = new();
    private readonly Dictionary<string, EtsDevice> devices = new();
    private readonly HashSet<string> functionIds = [];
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
            if (!structures.TryAdd(Path.GetFileNameWithoutExtension(parts[^1]), root))
                throw new EtsImportException(EtsError.MultipleProjects);
        }
    }

    internal EtsProject Resolve()
    {
        var projects = metadata?.Elements(ns + "Project").Take(2).ToArray();
        if (projects is not { Length: 1 })
            throw new EtsImportException(projects?.Length > 1 ? EtsError.MultipleProjects : EtsError.InvalidProject);
        var id = Required(projects[0], "Id");
        var information = projects[0].Element(ns + "ProjectInformation");
        var name = Required(information, "Name");
        ResolveCatalog();
        var installations = new List<EtsInstallation>();
        var keys = new HashSet<string>();
        var anonymousSites = new HashSet<XNode>(XNode.EqualityComparer);
        if (structures.Count == 0 && (options.ImportDevices || options.ImportStructure))
            throw new EtsImportException(EtsError.InvalidProject);
        foreach (var (file, root) in structures)
        {
            var owner = root.Element(ns + "Project");
            if (root.Elements(ns + "Project").Skip(1).Any() ||
                (Text(owner, "Id") is string source && source != id))
                throw new EtsImportException(EtsError.MultipleProjects);
            var nodes = root.Descendants(ns + "Installation").ToList();
            if (nodes.Count == 0)
            {
                if (!root.Descendants(ns + "Topology").Any() && !root.Descendants(ns + "Locations").Any())
                    throw new EtsImportException(EtsError.InvalidProject);
                nodes.Add(root);
            }
            foreach (var node in nodes)
            {
                // InstallationId is an optional KNXnet/IP setting. Numbered documents
                // can represent separate installations even if that setting is absent.
                var key = Text(node, "Id") ?? (nodes.Count == 1 ? file : Text(node, "InstallationId"));
                if (key == null || !keys.Add(key)) throw new EtsImportException(EtsError.MultipleProjects);
                if (structures.Count > 1 && Text(node, "Id") == null && Text(node, "InstallationId") == null &&
                    !anonymousSites.Add(node))
                    throw new EtsImportException(EtsError.MultipleProjects);
                devices.Clear();
                located.Clear();
                functionIds.Clear();
                var groups = options.ImportDevices ? ReadGroups(node) : new Groups();
                currentGroups = groups;
                var areas = options.ImportDevices ? ReadTopology(node) : [];
                var spaces = new List<EtsSpace>();
                if (options.ImportStructure)
                    foreach (var space in node.Descendants(ns + "Locations").Elements(ns + "Space"))
                        spaces.Add(ReadSpace(space, 1));
                installations.Add(new(key, Text(node, "Name"), Text(node, "DefaultLine"),
                    areas, devices.Values.ToList().AsReadOnly(), spaces.AsReadOnly())
                {
                    GroupRanges = groups.Ranges.AsReadOnly(), GroupAddresses = groups.Addresses.AsReadOnly()
                });
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return new(id, name, version, installations.SelectMany(i => i.Spaces).ToList().AsReadOnly(),
            installations.SelectMany(i => i.Devices).ToList().AsReadOnly(),
            products.Values.ToList().AsReadOnly(), warnings.AsReadOnly())
        {
            FullImport = options.ImportStructure && options.ImportDevices,
            ProjectNumber = Text(information, "ProjectNumber"),
            GroupAddressStyle = Text(information, "GroupAddressStyle"),
            Installations = installations.AsReadOnly(),
            Applications = applications.Values.ToList().AsReadOnly()
        };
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
            space.Elements(ns + "Space").Select(child => ReadSpace(child, depth + 1)).ToList().AsReadOnly(), refs.AsReadOnly())
        {
            Functions = space.Elements(ns + "Function").Select(ReadFunction).ToArray()
        };
    }

    private EtsFunction ReadFunction(XElement node)
    {
        cancellation.ThrowIfCancellationRequested();
        var id = Required(node, "Id");
        if (!functionIds.Add(id)) throw new EtsImportException(EtsError.InvalidProject);
        EtsFunctionType? type = null;
        if (Text(node, "Type") is string key)
            type = functionTypes.GetValueOrDefault(key) ?? new(key, null);

        var bindings = new List<EtsFunctionBinding>();
        // Structure-only imports do not load the group address catalog.
        if (options.ImportDevices)
        {
            var seen = new HashSet<(string Address, string Role)>();
            foreach (var reference in node.Elements(ns + "GroupAddressRef"))
            {
                var target = Text(reference, "RefId");
                if (target == null || !currentGroups.Ids.TryGetValue(target, out var address))
                {
                    warnings.Add(new(EtsWarningCode.MissingGroupAddress, target));
                    continue;
                }
                var name = Text(reference, "Name");
                var role = Text(reference, "Role") ?? name ?? "Unspecified";
                if (seen.Add((address, role))) bindings.Add(new(address, role, name));
            }
        }
        return new(id, Text(node, "Name") ?? id, type, bindings.AsReadOnly());
    }

    private static string? Text(XElement? node, string key) =>
        node?.Attribute(key)?.Value.Trim() is { Length: > 0 } text ? text : null;

    private static string Required(XElement? node, string key) =>
        Text(node, key) ?? throw new EtsImportException(EtsError.InvalidProject);

    private static int? Number(XElement? node) =>
        int.TryParse(Text(node, "Address"), out var number) ? number : null;
}
