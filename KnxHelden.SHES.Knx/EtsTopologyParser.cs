using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

internal sealed partial class EtsXmlParser
{
    private IReadOnlyList<EtsArea> ReadTopology(XElement installation)
    {
        var areas = new List<EtsArea>();
        var addresses = new HashSet<(int, int, int)>();
        foreach (var topology in installation.Descendants(ns + "Topology"))
        {
            foreach (var area in topology.Elements(ns + "Area"))
            {
                cancellation.ThrowIfCancellationRequested();
                var areaNumber = ValidNumber(area, "Address", 15);
                if (areas.Any(a => a.Number == areaNumber)) throw new EtsImportException(EtsError.InvalidProject);
                var lines = new List<EtsLine>();
                foreach (var line in area.Elements(ns + "Line"))
                {
                    var lineNumber = ValidNumber(line, "Address", 15);
                    if (lines.Any(l => l.Number == lineNumber)) throw new EtsImportException(EtsError.InvalidProject);
                    var segments = new List<EtsSegment>();
                    foreach (var segment in line.Elements(ns + "Segment"))
                    {
                        var number = Text(segment, "Number") == null && !line.Elements(ns + "Segment").Skip(1).Any()
                            ? 0 : ValidNumber(segment, "Number", 127);
                        if (segments.Any(s => s.Number == number)) throw new EtsImportException(EtsError.InvalidProject);
                        var medium = Text(segment, "MediumTypeRefId") ?? Text(line, "MediumTypeRefId");
                        segments.Add(new(number, Text(segment, "Id"), Text(segment, "Name"),
                            Text(segment, "Description"), Text(segment, "Comment"), Text(segment, "Puid"),
                            medium, ResolveMedium(medium), Text(segment, "DomainAddress")));
                    }
                    var lineMedium = Text(line, "MediumTypeRefId") ?? segments.FirstOrDefault(s => s.Number == 0)?.MediumId;
                    lines.Add(new(lineNumber, Text(line, "Id"), Text(line, "Name"), Text(line, "Description"),
                        Text(line, "Comment"), Text(line, "Puid"), lineMedium, ResolveMedium(lineMedium),
                        Text(line, "DomainAddress"), segments.AsReadOnly()));
                }
                areas.Add(new(areaNumber, Text(area, "Id"), Text(area, "Name"), Text(area, "Description"),
                    Text(area, "Comment"), Text(area, "Puid"), lines.AsReadOnly()));
            }

            // Includes unassigned devices and devices directly below a pre-ETS6 line.
            foreach (var node in topology.Descendants(ns + "DeviceInstance"))
            {
                cancellation.ThrowIfCancellationRequested();
                var device = ReadDevice(node);
                if (!devices.TryAdd(device.Id, device)) throw new EtsImportException(EtsError.InvalidProject);
                if (device.Area is not int area || device.Line is not int line) continue;
                foreach (var number in device.AdditionalAddresses.Select(a => a.Number).Prepend(device.Number))
                    if (number is >= 0 and <= 255 && !addresses.Add((area, line, number.Value)))
                        throw new EtsImportException(EtsError.DuplicateAddress);
            }
        }
        return areas.AsReadOnly();
    }

    private EtsDevice ReadDevice(XElement node)
    {
        var id = Required(node, "Id");
        var productId = Text(node, "ProductRefId");
        products.TryGetValue(productId ?? "", out var product);
        if (productId != null && product == null) warnings.Add(new(EtsWarningCode.MissingProduct, productId));
        if (product?.ManufacturerId is string manufacturer && product.ManufacturerName == null && manufacturers.Count > 0)
            warnings.Add(new(EtsWarningCode.MissingManufacturer, manufacturer));

        var hardwareProgramId = Text(node, "Hardware2ProgramRefId");
        var programs = product?.Hardware?.Programs;
        var program = hardwareProgramId == null
            ? programs?.Count == 1 ? programs[0] : null
            : programs?.FirstOrDefault(p => p.Id == hardwareProgramId);
        if (hardwareProgramId != null && program == null)
            warnings.Add(new(EtsWarningCode.MissingHardwareProgram, hardwareProgramId));
        var refs = program?.ApplicationIds ?? [];
        if (hardwareProgramId == null && programs?.Count > 1)
            warnings.Add(new(EtsWarningCode.MissingHardwareProgram, id));
        foreach (var app in refs)
            if (!applications.ContainsKey(app)) warnings.Add(new(EtsWarningCode.MissingApplication, app));

        var area = Number(node.Ancestors(ns + "Area").FirstOrDefault());
        var line = Number(node.Ancestors(ns + "Line").FirstOrDefault());
        var segment = node.Ancestors(ns + "Segment").FirstOrDefault();
        var number = Number(node);
        if (number is < 0 or > 255 || (number == null && Text(node, "Address") != null))
            warnings.Add(new(EtsWarningCode.InvalidAddress, id));
        else if (area == null || line == null || number == null)
            warnings.Add(new(EtsWarningCode.IncompleteAddress, id));

        var extra = new List<EtsAdditionalAddress>();
        foreach (var address in node.Elements(ns + "AdditionalAddresses").Elements(ns + "Address"))
        {
            var value = Number(address);
            if (value is < 0 or > 255 || (value == null && Text(address, "Address") != null))
            {
                warnings.Add(new(EtsWarningCode.InvalidAddress, id));
                value = null;
            }
            extra.Add(new(value, Text(address, "Name"), Text(address, "Description"), Text(address, "Comment")));
        }

        return new(id, Text(node, "Name") ?? product?.Name ?? id, Text(node, "Comment"),
            Text(node, "Description"), productId, product?.OrderNumber, area, line, number)
        {
            SourceAddress = Text(node, "Address"),
            Segment = segment == null ? null : (int?)segment.Attribute("Number") ?? 0,
            Puid = Text(node, "Puid"), SerialNumber = Text(node, "SerialNumber"), UniqueId = Text(node, "UniqueId"),
            HardwareProgramId = hardwareProgramId ?? program?.Id, ApplicationIds = refs,
            InstallationHints = Text(node, "InstallationHints"), CompletionStatus = Text(node, "CompletionStatus"),
            LastModified = Text(node, "LastModified"), LastDownload = Text(node, "LastDownload"),
            IndividualAddressLoaded = Flag(node, "IndividualAddressLoaded"),
            ApplicationProgramLoaded = Flag(node, "ApplicationProgramLoaded"), ParametersLoaded = Flag(node, "ParametersLoaded"),
            Objects = ReadObjects(node, refs),
            AdditionalAddresses = extra.AsReadOnly(),
            Channels = node.Descendants(ns + "ChannelInstance")
                .Concat(node.Elements(ns + "GroupObjectTree").Descendants(ns + "Node")
                    .Where(c => Text(c, "Type") == "Channel"))
                .Select(c => new EtsChannel(
                Text(c, "RefId") ?? Required(c, "Id"), Text(c, "Text") ?? Text(c, "Name"), Text(c, "Number"))).DistinctBy(c => c.Id).ToArray()
        };
    }

    private string? ResolveMedium(string? id)
    {
        if (id == null) return null;
        if (media.TryGetValue(id, out var name)) return name;
        warnings.Add(new(EtsWarningCode.UnknownMedium, id));
        return id;
    }

    private static int ValidNumber(XElement node, string key, int max) =>
        int.TryParse(Text(node, key), out var n) && n >= 0 && n <= max
            ? n : throw new EtsImportException(EtsError.InvalidProject);
}
