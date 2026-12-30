#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using System.Collections.Generic;

namespace KnxHelden.SHES.Services.Knx;

internal static class KnxProjectMapper
{
    internal static Project Map(EtsProject source, IReadOnlyList<Manufacturer>? existing = null,
        ICollection<EtsWarning>? warnings = null, List<EtsImportMapping>? mappings = null,
        IReadOnlyList<EtsImportMapping>? known = null)
    {
        var project = new Project { Name = source.Name == source.Id ? "KNX" : source.Name };
        project.Number = source.ProjectNumber ?? string.Empty;
        var previous = (known ?? []).Where(m => m.EntityType is "Application" or "Product")
            .GroupBy(m => (m.EntityType, m.ExternalId)).ToDictionary(g => g.Key, g => g.First().EntityId);
        void Add(string type, Guid id, Guid parent, string? external, string kind = "ExternalId")
        {
            if (string.IsNullOrWhiteSpace(external)) return;
            mappings?.Add(new EtsImportMapping
            {
                Id = Guid.NewGuid(), ProjectId = project.Id, EntityId = id, ParentId = parent,
                EntityType = type, KeyKind = kind, ExternalId = external
            });
        }
        void Topology(string type, Guid id, Guid parent, string? external, string? puid)
        {
            if (!string.IsNullOrWhiteSpace(external)) Add(type, id, parent, external);
            else Add(type, id, parent, puid, "Puid");
        }

        Add("Project", project.Id, project.Id, source.Id, "SourceId");
        var applications = new Dictionary<string, Guid>();
        foreach (var app in source.Applications)
        {
            var local = new KnxApplication
            {
                ProjectId = project.Id, Name = app.Name == app.Id ? null : app.Name,
                Number = app.Number, Version = app.Version, ProgramType = app.ProgramType
            };
            local.Id = previous.GetValueOrDefault(("Application", app.Id), local.Id);
            Add("Application", local.Id, project.Id, app.Id);
            applications.Add(app.Id, local.Id);
            project.KnxApplications.Add(local);
        }

        // Catalog entries and hardware variants are product-local snapshots. They
        // need only stable local slots, never an ETS reference after deserialization.
        var programsByProduct = new Dictionary<Guid, int>();
        var programs = new Dictionary<(Guid, string), string>();
        string? Program(KnxProductInfo? product, string? key)
        {
            if (product == null || key == null) return null;
            if (!programs.TryGetValue((product.Id, key), out var local))
            {
                local = product.Id.ToString() + "/" + programsByProduct.GetValueOrDefault(product.Id);
                programsByProduct[product.Id] = programsByProduct.GetValueOrDefault(product.Id) + 1;
                programs[(product.Id, key)] = local;
            }
            return local;
        }
        var products = source.Products.ToDictionary(p => p.Id, p => new KnxProductInfo
        {
            ProjectId = project.Id, Name = p.Name == p.Id ? null : p.Name, OrderNumber = p.OrderNumber,
            ManufacturerName = ManufacturerDirectory.Normalize(p.ManufacturerName) is { Length: > 0 } name ? name : null,
            HardwareName = p.Hardware?.Name,
            HardwareSerialNumber = p.Hardware?.SerialNumber, HardwareVersion = p.Hardware?.Version,
            BusCurrent = p.Hardware?.BusCurrent, IsRailMounted = p.IsRailMounted,
            WidthInMillimeter = p.WidthInMillimeter, IsCoupler = p.Hardware?.IsCoupler,
            IsAccessory = p.Hardware?.IsAccessory, IsPowerSupply = p.Hardware?.IsPowerSupply,
            DefaultLanguage = p.DefaultLanguage, TranslationsJson = JsonSerializer.Serialize(p.Translations),
        });
        var manufacturerIds = source.Products.ToDictionary(p => p.Id, p => p.ManufacturerId);
        foreach (var original in source.Products)
        {
            var product = products[original.Id];
            product.Id = previous.GetValueOrDefault(("Product", original.Id), product.Id);
            Add("Product", product.Id, project.Id, original.Id);
            product.HardwareProgramsJson = JsonSerializer.Serialize((original.Hardware?.Programs ?? [])
                .Select(p => new EtsHardwareProgram(Program(product, p.Id)!, null,
                    p.ApplicationIds.Where(applications.ContainsKey).Select(id => applications[id].ToString()).ToArray())));
            product.CatalogItemsJson = JsonSerializer.Serialize(original.CatalogItems.Select((c, i) =>
                c with { Id = i.ToString(), HardwareProgramId = Program(product, c.HardwareProgramId) }));
            project.KnxProducts.Add(product);
        }

        var manufacturers = new ManufacturerDirectory(existing ?? []);
        foreach (var site in source.Installations)
        {
            var installation = new KnxInstallation
            {
                Name = site.Name ?? "KNX", ProjectId = project.Id,
                AddressStyle = source.GroupAddressStyle switch
                {
                    "Free" or "FreeLevel" => GroupAddressStyle.Free,
                    "TwoLevel" => GroupAddressStyle.TwoLevel,
                    _ => GroupAddressStyle.ThreeLevel
                }
            };
            project.KnxInstallations.Add(installation);
            Add("Site", installation.Id, project.Id, site.Id);
            MapTopology(site, installation);
            var groups = MapGroups(site, installation);
            var devices = new Dictionary<string, Device>();
            foreach (var item in site.Devices)
            {
                products.TryGetValue(item.ProductId ?? "", out var product);
                var device = new Device
                {
                    Type = DeviceType.Unknown,
                    ProjectId = project.Id, BusType = BusType.Knx, Name = item.Name == item.Id ? "KNX" : item.Name,
                    Comment = item.Comment, Description = item.Description,
                    OrderNumber = item.OrderNumber, IsRailMounted = product?.IsRailMounted == true
                };
                if (product != null)
                {
                    var match = manufacturers.Resolve(product.ManufacturerName, out var manufacturer);
                    device.ManufacturerId = manufacturer?.Id;
                    // Only new rows may be attached through the imported project graph.
                    if (match == ManufacturerMatch.Created) device.Manufacturer = manufacturer;
                    if (match == ManufacturerMatch.Ambiguous)
                        warnings?.Add(new(EtsWarningCode.AmbiguousManufacturer, product.ManufacturerName));
                    if (match == ManufacturerMatch.Missing && !source.Warnings.Any(w =>
                        w.Code == EtsWarningCode.MissingManufacturer && w.Reference == manufacturerIds[item.ProductId!]))
                        warnings?.Add(new(EtsWarningCode.MissingManufacturer, item.Name));
                }
                var participant = installation.AddParticipant(device, item.Area, item.Line, item.Number);
                if (item.Number == null && item.SourceAddress != null) participant.AddressIssue = KnxAddressIssue.Invalid;
                Add("Participant", participant.Id, installation.Id, item.Id);
                Add("ParticipantUnique", participant.Id, installation.Id, item.UniqueId, "UniqueId");
                participant.Product = product;
                participant.ProductId = product?.Id;
                participant.SerialNumber = item.SerialNumber;
                participant.ProgramKey = Program(product, item.HardwareProgramId);
                participant.ApplicationIds = item.ApplicationIds.Where(applications.ContainsKey)
                    .Select(id => applications[id]).ToList();
                participant.InstallationHints = item.InstallationHints;
                participant.CompletionStatus = item.CompletionStatus;
                participant.LastModified = item.LastModified;
                participant.LastDownload = item.LastDownload;
                participant.IndividualAddressLoaded = item.IndividualAddressLoaded;
                participant.ApplicationProgramLoaded = item.ApplicationProgramLoaded;
                participant.ParametersLoaded = item.ParametersLoaded;
                if (item.Segment is int number && participant.Line != null)
                {
                    participant.Segment = participant.Line.Segments.Single(s => s.Number == number);
                    participant.SegmentId = participant.Segment.Id;
                }
                foreach (var address in item.AdditionalAddresses)
                    participant.AdditionalAddresses.Add(new KnxAdditionalAddress
                    {
                        Number = address.Number, Name = address.Name, Description = address.Description, Comment = address.Comment
                    });
                var channels = new Dictionary<string, KnxChannel>();
                foreach (var channel in item.Channels)
                {
                    var value = new KnxChannel { Name = channel.Name, Number = channel.Number };
                    Add("Channel", value.Id, participant.Id, channel.Id);
                    participant.Channels.Add(value);
                    channels.Add(channel.Id, value);
                }
                foreach (var obj in item.Objects)
                {
                    var channel = obj.ChannelId == null ? null : channels.GetValueOrDefault(obj.ChannelId);
                    var mapped = new KnxComObject
                    {
                        InstallationId = installation.Id, ParticipantId = participant.Id, Channel = channel,
                        ChannelId = channel?.Id, Number = obj.Number, Name = obj.Name,
                        FunctionText = obj.FunctionText, BitLength = obj.BitLength, Communication = obj.Communication,
                        Read = obj.Read, Write = obj.Write, Transmit = obj.Transmit, Update = obj.Update,
                        ReadOnInit = obj.ReadOnInit, DatapointTypes = MapTypes(obj.DatapointTypes)
                    };
                    Add("Object", mapped.Id, participant.Id, obj.Id);
                    participant.Objects.Add(mapped);
                    foreach (var link in obj.Associations)
                        mapped.Associations.Add(new KnxAssociation
                        {
                            InstallationId = installation.Id, ComObjectId = mapped.Id,
                            GroupAddress = groups[link.GroupAddressId], GroupAddressId = groups[link.GroupAddressId].Id,
                            SortOrder = link.SortOrder, IsSending = link.IsSending
                        });
                }
                devices.Add(item.Id, device);
            }
            var types = new Dictionary<string, KnxFunctionType>();
            foreach (var space in site.Spaces)
                project.Items.Add(MapSpace(space, project, devices, installation, groups, types, site.Id, site.Id));
            foreach (var unassigned in devices.Values)
                project.Items.Add(unassigned);
        }
        if (project.KnxInstallations.Count == 0)
            project.KnxInstallations.Add(new KnxInstallation { Name = "KNX", ProjectId = project.Id });
        return project;

        Dictionary<string, KnxGroupAddress> MapGroups(EtsInstallation site, KnxInstallation installation)
        {
            var addresses = new Dictionary<string, KnxGroupAddress>();
            var ranges = new Dictionary<string, KnxGroupRange>();
            foreach (var source in site.GroupRanges)
            {
                var range = new KnxGroupRange
                {
                    InstallationId = installation.Id, Name = source.Name,
                    Start = source.Start, End = source.End, SortOrder = source.SortOrder,
                    Parent = source.ParentId == null ? null : ranges[source.ParentId]
                };
                Add("Range", range.Id, installation.Id, source.Id);
                ranges.Add(source.Id, range);
                installation.GroupRanges.Add(range);
            }
            foreach (var source in site.GroupAddresses)
            {
                var address = new KnxGroupAddress
                {
                    InstallationId = installation.Id, Name = source.Name,
                    Address = new KnxGroupAddressValue(source.Address), Description = source.Description,
                    Range = source.RangeId == null ? null : ranges[source.RangeId],
                    DatapointTypes = MapTypes(source.DatapointTypes)
                };
                Add("Address", address.Id, installation.Id, source.Id);
                installation.GroupAddresses.Add(address);
                addresses.Add(source.Id, address);
            }
            return addresses;
        }

        void MapTopology(EtsInstallation source, KnxInstallation installation)
        {
            foreach (var a in source.Areas)
            {
                var area = new KnxArea
                {
                    InstallationId = installation.Id, Number = a.Number, Name = a.Name, Description = a.Description, Comment = a.Comment
                };
                Topology("Area", area.Id, installation.Id, a.Id, a.Puid);
                installation.Areas.Add(area);
                foreach (var l in a.Lines)
                {
                    var line = new KnxLine
                    {
                        InstallationId = installation.Id, AreaId = area.Id, Area = area,
                        Number = l.Number, Name = l.Name,
                        Description = l.Description, Comment = l.Comment, Medium = l.Medium,
                        DomainAddress = l.DomainAddress
                    };
                    Topology("Line", line.Id, area.Id, l.Id, l.Puid);
                    if (l.Id != null && l.Id == source.DefaultLineId) installation.DefaultLineId = line.Id;
                    area.Lines.Add(line);
                    foreach (var s in l.Segments)
                    {
                        var segment = new KnxSegment
                        {
                            LineId = line.Id, Number = s.Number, Name = s.Name,
                            Description = s.Description, Comment = s.Comment,
                            Medium = s.Medium, DomainAddress = s.DomainAddress
                        };
                        Topology("Segment", segment.Id, line.Id, s.Id, s.Puid);
                        line.Segments.Add(segment);
                    }
                }
            }
        }

        ProjectItem MapSpace(EtsSpace space, Project project, Dictionary<string, Device> devices,
            KnxInstallation installation, Dictionary<string, KnxGroupAddress> groups,
            Dictionary<string, KnxFunctionType> types, string siteId, string path)
        {
            ProjectItem item = space.Kind switch
            {
                SpaceKind.Building => new Building(),
                SpaceKind.BuildingPart => new BuildingPart(),
                SpaceKind.Floor => new Floor(),
                SpaceKind.Room => new Room(),
                SpaceKind.Corridor => new Corridor(),
                SpaceKind.Stair => new Stair(),
                SpaceKind.Cabinet => new Cabinet(),
                _ => new ProjectItem()
            };
            item.ProjectId = project.Id;
            item.Name = space.Id == space.Name ? space.Kind.ToString() : space.Name;
            var spaceKey = space.Id == null ? path + "/~" + space.Kind + "/" + Uri.EscapeDataString(space.Name)
                : siteId + "/" + space.Id;
            Add("Space", item.Id, project.Id, spaceKey, "EtsSpaceKey");
            foreach (var source in space.Functions)
            {
                KnxFunctionType? type = null;
                if (source.Type is { } definition && !types.TryGetValue(definition.Id, out type))
                {
                    type = new KnxFunctionType
                    {
                        InstallationId = installation.Id, StandardType = ReadType(definition.Id),
                        Name = definition.Name == definition.Id ? null : definition.Name
                    };
                    Add("FunctionType", type.Id, installation.Id, definition.Id);
                    types.Add(definition.Id, type);
                    installation.FunctionTypes.Add(type);
                }
                var function = new BuildingFunction
                {
                    ProjectId = project.Id, InstallationId = installation.Id, LocationId = item.Id,
                    Name = source.Name, Status = FunctionStatus.Suggested
                };
                Add("Function", function.Id, installation.Id, source.Id);
                function.AssignType(type);
                if (function.Name == source.Id) function.Name = function.Kind;
                foreach (var binding in source.Bindings)
                {
                    var address = groups[binding.GroupAddressId];
                    function.Bindings.Add(new KnxSignalBinding
                    {
                        FunctionId = function.Id, InstallationId = installation.Id, FromEts = true,
                        GroupAddressId = address.Id, GroupAddress = address, Role = binding.Role, EtsName = binding.Name
                    });
                }
                installation.Functions.Add(function);
            }
            foreach (var child in space.Children)
                item.Children.Add(MapSpace(child, project, devices, installation, groups, types, siteId, spaceKey));
            foreach (var id in space.DeviceIds)
            {
                item.Children.Add(devices[id]);
                devices.Remove(id);
            }
            return item;
        }
    }

    private static List<KnxDpt> MapTypes(IEnumerable<EtsDatapointType> types) =>
        types.Select(t => new KnxDpt { Main = t.Main, Sub = t.Sub }).ToList();

    internal static StandardFunctionType ReadType(string id) => id switch
    {
        "FT-1" => StandardFunctionType.LightSwitching,
        "FT-2" or "FT-6" => StandardFunctionType.LightDimming,
        "FT-3" or "FT-7" => StandardFunctionType.SunProtection,
        "FT-8" => StandardFunctionType.HeatingSwitching,
        "FT-4" or "FT-5" or "FT-9" => StandardFunctionType.HeatingContinuous,
        "FT-10" => StandardFunctionType.SocketSwitching,
        _ => StandardFunctionType.Custom
    };
}
