using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

internal sealed partial class EtsXmlParser
{
    private readonly Dictionary<string, XElement> definitions = new();
    private readonly Dictionary<(string Module, string Argument), int> offsets = new();

    private readonly Dictionary<string, int> allocationSizes = new();
    private readonly Dictionary<string, int> starts = new();
    private readonly Dictionary<(string Module, string Argument), (string Allocator, string? Parent)> allocations = new();

    // Keep only object attributes and module offsets from the streamed application programs.
    private void IndexObject(XmlReader reader, ref string? module)
    {
        if (reader.LocalName == "Module")
            module = reader.IsEmptyElement ? null : reader.GetAttribute("Id");
        else if (reader.LocalName == "Argument" && reader.GetAttribute("Id") is string arg &&
            int.TryParse(reader.GetAttribute("Allocates"), out var size)) allocationSizes[arg] = size;
        else if (reader.LocalName == "Allocator" && reader.GetAttribute("Id") is string allocator &&
            int.TryParse(reader.GetAttribute("Start"), out var start)) starts[allocator] = start;
        else if (reader.LocalName == "NumericArg" && module != null && reader.GetAttribute("RefId") is string argument)
        {
            if (int.TryParse(reader.GetAttribute("Value"), out var offset)) offsets[(module, argument)] = offset;
            else if (reader.GetAttribute("AllocatorRefId") is string reference)
                allocations[(module, argument)] = (reference, reader.GetAttribute("BaseValue"));
        }
        else if (reader.LocalName is "ComObject" or "ComObjectRef" && reader.GetAttribute("Id") is string id)
        {
            var element = new XElement(reader.LocalName);
            while (reader.MoveToNextAttribute())
                if (reader.NamespaceURI.Length == 0) element.SetAttributeValue(reader.LocalName, reader.Value);
            reader.MoveToElement();
            definitions[id] = element;
        }
    }

    private bool TryOffset(string program, Match match, string argument, out int offset)
    {
        offset = 0;
        var parent = program + "_" + match.Groups["module"].Value;
        var nested = match.Groups["child"].Success;
        var module = nested ? program + "_" + match.Groups["definition"].Value + "_" + match.Groups["child"].Value : parent;

        bool Resolve(string key, string arg, string instance, out int value, out string? baseArg)
        {
            baseArg = null;
            if (offsets.TryGetValue((key, arg), out value)) return true;
            if (!allocations.TryGetValue((key, arg), out var allocation) ||
                !starts.TryGetValue(allocation.Allocator, out var first) ||
                !allocationSizes.TryGetValue(arg, out var stride) || stride <= 0 ||
                !int.TryParse(instance, out var index) || index < 1) return false;
            var result = first + (long)(index - 1) * stride;
            if (result is < 0 or > int.MaxValue) return false;
            value = (int)result;
            baseArg = allocation.Parent;
            return true;
        }

        // Each repeated module reserves a block. Child offsets can be relative to a parent argument.
        var rootIndex = match.Groups["index"].Value;
        var localIndex = nested ? match.Groups["local"].Value.Split('-')[^1] : rootIndex;
        if (!Resolve(module, argument, localIndex, out offset, out var baseArg)) return false;
        if (baseArg == null) return true;
        if (!nested || !Resolve(parent, baseArg, rootIndex, out var origin, out var upstream) ||
            upstream != null || origin < 0 || offset > int.MaxValue - origin) return false;
        offset += origin;
        return true;
    }

    private IReadOnlyList<EtsComObject> ReadObjects(XElement device, IReadOnlyList<string> programs)
    {
        var channels = new Dictionary<string, string>();
        foreach (var channel in device.Elements(ns + "GroupObjectTree").Descendants(ns + "Node"))
            if (Text(channel, "Type") == "Channel" && Text(channel, "RefId") is string channelId)
                foreach (var key in Tokens(Text(channel, "GroupObjectInstances"))) channels.TryAdd(key, channelId);

        var objects = new List<EtsComObject>();
        foreach (var node in device.Elements(ns + "ComObjectInstanceRefs").Elements(ns + "ComObjectInstanceRef"))
        {
            cancellation.ThrowIfCancellationRequested();
            var id = Required(node, "RefId");
            // Module instances use MD-x_M-y_MI-z_O-... while definitions use MD-x_O-....
            var match = Regex.Match(id, @"^(?<module>(?<definition>MD-\d+)_M-\d+)_MI-(?<index>\d+)_(?:(?<child>(?<sub>SM-\d+)_M-\d+)_MI-(?<local>[\d-]+)_\k<sub>_)?(?<object>O-.+)$");
            var sub = match.Groups["sub"].Success ? match.Groups["sub"].Value + "_" : "";
            var key = match.Success ? match.Groups["definition"].Value + "_" + sub + match.Groups["object"].Value : id;
            var target = programs.Select(p => p + "_" + key).Prepend(key)
                .Select(k => definitions.GetValueOrDefault(k)).FirstOrDefault(d => d != null);
            var definition = definitions.GetValueOrDefault(Text(target, "RefId") ?? "");
            string? Attribute(string name) => Text(node, name) ?? Text(target, name) ?? Text(definition, name);
            bool? ObjectFlag(string name)
            {
                foreach (var source in new[] { node, target, definition })
                    switch (Text(source, name + "Flag"))
                    {
                        case "Enabled" or "true" or "1": return true;
                        case "Disabled" or "false" or "0": return false;
                    }
                return null;
            }

            var explicitNumber = Text(node, "Number") ?? Text(node, "ObjectNumber");
            var offset = 0;
            if (!int.TryParse(explicitNumber ?? Attribute("Number"), out var number) ||
                (explicitNumber == null && Attribute("BaseNumber") is string argument &&
                    !programs.Any(p => TryOffset(p, match, argument, out offset))) ||
                number < 0 || offset < 0 || number > int.MaxValue - offset)
            {
                warnings.Add(new(EtsWarningCode.MissingObject, id));
                continue;
            }
            number += offset;
            // Preserve each instance and its associations. The analyzer flags number collisions.
            var size = Tokens(Attribute("ObjectSize"));
            int? bits = size.Length == 2 && int.TryParse(size[0], out var n) && n > 0 && n <= int.MaxValue / 8
                ? size[1] switch { "Bit" or "Bits" => n, "Byte" or "Bytes" => n * 8, _ => (int?)null } : null;
            objects.Add(new(id, number, Text(node, "ChannelId") ?? channels.GetValueOrDefault(id),
                Attribute("Text") ?? Attribute("Name"), Attribute("FunctionText"), bits,
                ObjectFlag("Communication"), ObjectFlag("Read"), ObjectFlag("Write"), ObjectFlag("Transmit"),
                ObjectFlag("Update"), ObjectFlag("ReadOnInit"), Types(Attribute("DatapointType"), id), Links(node)));
        }
        return objects.AsReadOnly();
    }
}
