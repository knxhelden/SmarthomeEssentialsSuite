using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

internal sealed partial class EtsXmlParser
{
    private readonly Dictionary<string, string> manufacturers = new();
    private readonly Dictionary<string, string> media = new();
    private readonly Dictionary<string, List<EtsCatalogItem>> catalog = new();
    private readonly Dictionary<string, EtsApplication> applications = new();

    private readonly Dictionary<string, EtsFunctionType> functionTypes = new();

    internal void ReadMaster(XElement root)
    {
        foreach (var type in root.Descendants(ns + "FunctionType"))
            if (Text(type, "Id") is string key)
                functionTypes[key] = new(key, Text(type, "Text"));
        foreach (var m in root.Descendants(ns + "Manufacturer"))
            if (Text(m, "Id") is string id && Text(m, "Name") is string name) manufacturers[id] = name;
        foreach (var m in root.Descendants(ns + "MediumType"))
            if (Text(m, "Id") is string id && Text(m, "Name") is string name) media[id] = name;
    }

    internal void ReadCatalog(XElement root)
    {
        foreach (var item in root.Descendants(ns + "CatalogItem"))
        {
            cancellation.ThrowIfCancellationRequested();
            if (Text(item, "ProductRefId") is not string product) continue;
            if (!catalog.TryGetValue(product, out var variants)) catalog[product] = variants = [];
            variants.Add(new(Required(item, "Id"), Text(item, "Name"), Text(item, "Number"),
                Text(item, "VisibleDescription"), Text(item, "Hardware2ProgramRefId")));
        }
    }

    // Application files can contain large parameter tables. Only read their headers.
    internal void ReadApplications(XmlReader reader)
    {
        string? module = null;
        while (reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "Module") module = null;
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.LocalName != "ApplicationProgram")
            {
                IndexObject(reader, ref module);
                continue;
            }
            var id = reader.GetAttribute("Id") ?? throw new EtsImportException(EtsError.InvalidProject);
            var app = new EtsApplication(id, reader.GetAttribute("Name"),
                int.TryParse(reader.GetAttribute("ApplicationNumber"), out var number) ? number : null,
                int.TryParse(reader.GetAttribute("ApplicationVersion"), out var versionNumber) ? versionNumber : null,
                reader.GetAttribute("MaskVersion"), reader.GetAttribute("ProgramType"));
            if (!applications.TryAdd(id, app) && applications[id] != app)
                throw new EtsImportException(EtsError.InvalidProject);
        }
    }

    internal void ReadProducts(XElement root, string manufacturerFolder)
    {
        if (root.Name != ns + "KNX") throw new EtsImportException(EtsError.UnsupportedSchema);
        var translations = new Dictionary<string, Dictionary<string, string>>();
        foreach (var translation in root.Descendants(ns + "Translation"))
        {
            if (Text(translation, "AttributeName") != "Text" || Text(translation, "Text") is not string text ||
                Text(translation.Parent, "RefId") is not string target ||
                Text(translation.Ancestors(ns + "Language").FirstOrDefault(), "Identifier") is not string language) continue;
            if (!translations.TryGetValue(target, out var names)) translations[target] = names = new();
            names[language] = text;
        }

        foreach (var node in root.Descendants(ns + "Hardware"))
        {
            cancellation.ThrowIfCancellationRequested();
            var manufacturer = Text(node.Ancestors(ns + "Manufacturer").FirstOrDefault(), "RefId") ?? manufacturerFolder;
            var programs = node.Elements(ns + "Hardware2Programs").Elements(ns + "Hardware2Program")
                .Concat(node.Elements(ns + "Hardware2Program"))
                .Select(p => new EtsHardwareProgram(Required(p, "Id"), Text(p, "MediumTypes"),
                    p.Descendants(ns + "ApplicationProgramRef").Select(a => Required(a, "RefId")).Distinct().ToArray()))
                .ToArray();
            var hardware = new EtsHardware(Text(node, "Id"), Text(node, "Name"), Text(node, "SerialNumber"),
                Text(node, "VersionNumber"), Quantity(node, "BusCurrent"), Flag(node, "IsCoupler"),
                Flag(node, "IsPowerSupply"), Flag(node, "IsAccessory"), programs);
            foreach (var product in node.Elements(ns + "Products").Elements(ns + "Product"))
            {
                var id = Required(product, "Id");
                var item = new EtsProduct(id, Text(product, "Text") ?? Text(product, "Name") ?? hardware.Name,
                    Text(product, "OrderNumber"))
                {
                    Hardware = hardware, ManufacturerId = manufacturer,
                    ManufacturerName = manufacturers.GetValueOrDefault(manufacturer),
                    IsRailMounted = Flag(product, "IsRailMounted"),
                    WidthInMillimeter = Quantity(product, "WidthInMillimeter"),
                    DefaultLanguage = Text(product, "DefaultLanguage"),
                    Translations = translations.GetValueOrDefault(id) ?? new()
                };
                if (!products.TryAdd(id, item)) throw new EtsImportException(EtsError.InvalidProject);
            }
        }
    }

    private void ResolveCatalog()
    {
        foreach (var (id, product) in products)
        {
            if (catalog.TryGetValue(id, out var entries))
                products[id] = product with { CatalogItems = entries.AsReadOnly(), Name = product.Name ?? entries[0].Name };
        }
    }

    private bool? Flag(XElement node, string key)
    {
        switch (Text(node, key))
        {
            case null: return null;
            case "1" or "true": return true;
            case "0" or "false": return false;
            default:
                warnings.Add(new(EtsWarningCode.InvalidValue, Text(node, "Id")));
                return null;
        }
    }

    private double? Quantity(XElement node, string key)
    {
        if (Text(node, key) is not string raw) return null;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) && value >= 0) return value;
        warnings.Add(new(EtsWarningCode.InvalidValue, Text(node, "Id")));
        return null;
    }
}
