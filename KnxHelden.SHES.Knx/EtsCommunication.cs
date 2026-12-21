using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

public readonly record struct EtsDatapointType(int Main, int? Sub);
public sealed record EtsGroupRange(string Id, string? ParentId, string? Name, int? Start, int? End, int SortOrder);
public sealed record EtsGroupAddress(string Id, string? RangeId, int Address, string? Name, string? Description,
    IReadOnlyList<EtsDatapointType> DatapointTypes);
public sealed record EtsAssociation(string GroupAddressId, bool IsSending, int SortOrder);
public sealed record EtsComObject(string Id, int Number, string? ChannelId, string? Name, string? FunctionText,
    int? BitLength, bool? Communication, bool? Read, bool? Write, bool? Transmit, bool? Update, bool? ReadOnInit,
    IReadOnlyList<EtsDatapointType> DatapointTypes, IReadOnlyList<EtsAssociation> Associations);

internal sealed partial class EtsXmlParser
{
    private sealed class Groups
    {
        public List<EtsGroupRange> Ranges { get; } = [];
        public List<EtsGroupAddress> Addresses { get; } = [];
        public Dictionary<string, string> Ids { get; } = new();
    }

    private Groups currentGroups = new();

    private Groups ReadGroups(XElement installation)
    {
        var groups = new Groups();
        var numbers = new HashSet<int>();
        var ranges = new HashSet<string>();
        var orders = new Dictionary<string, int>();
        foreach (var node in installation.Elements(ns + "GroupAddresses").Descendants())
        {
            cancellation.ThrowIfCancellationRequested();
            var parent = Text(node.Ancestors(ns + "GroupRange").FirstOrDefault(), "Id");
            if (node.Name == ns + "GroupRange")
            {
                var id = Required(node, "Id");
                int? Bound(string key) => Text(node, key) == null ? null : ValidNumber(node, key, 65535);
                var start = Bound("RangeStart");
                var end = Bound("RangeEnd");
                if (!ranges.Add(id) || start > end) throw new EtsImportException(EtsError.InvalidProject);
                var index = orders.GetValueOrDefault(parent ?? "");
                orders[parent ?? ""] = index + 1;
                groups.Ranges.Add(new(id, parent, Text(node, "Name"), start, end, index));
            }
            else if (node.Name == ns + "GroupAddress")
            {
                var id = Required(node, "Id");
                var number = ValidNumber(node, "Address", 65535);
                if (number == 0 || !numbers.Add(number) || !groups.Ids.TryAdd(id, id))
                    throw new EtsImportException(EtsError.InvalidProject);
                var prefix = id.LastIndexOf("_GA-", StringComparison.Ordinal);
                if (prefix >= 0 && !groups.Ids.TryAdd(id[(prefix + 1)..], id))
                    throw new EtsImportException(EtsError.InvalidProject);
                groups.Addresses.Add(new(id, parent, number, Text(node, "Name"), Text(node, "Description"),
                    Types(Text(node, "DatapointType"), id)));
            }
        }
        return groups;
    }

    private static string[] Tokens(string? value) =>
        value?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    private IReadOnlyList<EtsDatapointType> Types(string? value, string id)
    {
        var result = new List<EtsDatapointType>();
        foreach (var token in Tokens(value))
        {
            var subtype = token.StartsWith("DPST-", StringComparison.Ordinal);
            var mainOnly = token.StartsWith("DPT-", StringComparison.Ordinal);
            var parts = subtype ? token[5..].Split('-') : mainOnly ? [token[4..]] : token.Split('.');
            if (parts.Length is 1 or 2 && (!subtype || parts.Length == 2) &&
                ushort.TryParse(parts[0], out var main) && main > 0 &&
                (parts.Length == 1 || ushort.TryParse(parts[1], out _)))
                result.Add(new(main, parts.Length == 1 ? null : ushort.Parse(parts[1])));
            else warnings.Add(new(EtsWarningCode.InvalidDatapointType, id));
        }
        return result.Distinct().ToArray();
    }

    private IReadOnlyList<EtsAssociation> Links(XElement node)
    {
        var result = new List<EtsAssociation>();
        var seen = new HashSet<string>();
        void Add(string key, bool sending, int order)
        {
            if (!currentGroups.Ids.TryGetValue(key, out var id))
                warnings.Add(new(EtsWarningCode.MissingGroupAddress, key));
            else if (seen.Add(id))
            {
                if (sending && result.Any(a => a.IsSending)) throw new EtsImportException(EtsError.InvalidProject);
                result.Add(new(id, sending, order));
            }
        }
        var keys = Tokens(Text(node, "Links"));
        for (var i = 0; i < keys.Length; i++) Add(keys[i], i == 0, i);
        if (keys.Length == 0)
            foreach (var link in node.Elements(ns + "Connectors").Elements())
                if (link.Name == ns + "Send" || link.Name == ns + "Receive")
                    Add(Required(link, "GroupAddressRefId"), link.Name == ns + "Send", result.Count);
        return result.AsReadOnly();
    }
}
