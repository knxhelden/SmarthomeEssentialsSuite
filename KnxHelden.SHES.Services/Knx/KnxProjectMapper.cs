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
        var project = ResolveSource(source, existing, warnings);
        Localize(project, source, mappings ?? [], known ?? []);
        return project;
    }

    // Only the transient graph contains ETS references. Resolve relationships before
    // assigning the local identifiers used by the catalog and project repositories.
    internal static Project ResolveSource(EtsProject source, IReadOnlyList<Manufacturer>? existing = null,
        ICollection<EtsWarning>? warnings = null)
    {
        var project = new Project { Number = source.Id, Name = source.Name };
        var products = source.Products.ToDictionary(p => p.Id, p => new KnxProductInfo
        {
            ProjectId = project.Id, ExternalId = p.Id, Name = p.Name, OrderNumber = p.OrderNumber,
            ManufacturerRefId = p.ManufacturerId, ManufacturerName = ManufacturerDirectory.Normalize(p.ManufacturerName) is { Length: > 0 } name ? name : null,
            HardwareRefId = p.Hardware?.Id, HardwareName = p.Hardware?.Name,
            HardwareSerialNumber = p.Hardware?.SerialNumber, HardwareVersion = p.Hardware?.Version,
            BusCurrent = p.Hardware?.BusCurrent, IsRailMounted = p.IsRailMounted,
            WidthInMillimeter = p.WidthInMillimeter, IsCoupler = p.Hardware?.IsCoupler,
            IsAccessory = p.Hardware?.IsAccessory, IsPowerSupply = p.Hardware?.IsPowerSupply,
            DefaultLanguage = p.DefaultLanguage, TranslationsJson = JsonSerializer.Serialize(p.Translations),
            CatalogItemsJson = JsonSerializer.Serialize(p.CatalogItems),
            HardwareProgramsJson = JsonSerializer.Serialize(p.Hardware?.Programs ?? [])
        });
        foreach (var product in products.Values) project.KnxProducts.Add(product);
        foreach (var app in source.Applications)
            project.KnxApplications.Add(new KnxApplication
            {
                ProjectId = project.Id, ExternalId = app.Id, Name = app.Name, Number = app.Number,
                Version = app.Version, ProgramType = app.ProgramType, MaskVersion = app.MaskVersion
            });

        var manufacturers = new ManufacturerDirectory(existing ?? []);
        foreach (var site in source.Installations)
        {
            var installation = new KnxInstallation
            {
                Name = site.Name ?? "KNX", ProjectId = project.Id, ExternalId = site.Id,
                DefaultLineRefId = site.DefaultLineId,
                AddressStyle = source.GroupAddressStyle switch
                {
                    "Free" or "FreeLevel" => GroupAddressStyle.Free,
                    "TwoLevel" => GroupAddressStyle.TwoLevel,
                    _ => GroupAddressStyle.ThreeLevel
                }
            };
            project.KnxInstallations.Add(installation);
            MapTopology(site, installation);
            var groups = MapGroups(site, installation);
            var devices = new Dictionary<string, Device>();
            foreach (var item in site.Devices)
            {
                products.TryGetValue(item.ProductId ?? "", out var product);
                var device = new Device
                {
                    Type = DeviceType.Unknown,
                    ProjectId = project.Id, BusType = BusType.Knx, Name = item.Name,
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
                        w.Code == EtsWarningCode.MissingManufacturer && w.Reference == product.ManufacturerRefId))
                        warnings?.Add(new(EtsWarningCode.MissingManufacturer, item.Name));
                }
                var participant = installation.AddParticipant(device, item.Area, item.Line, item.Number);
                if (item.Number == null && item.SourceAddress != null) participant.AddressIssue = KnxAddressIssue.Invalid;
                participant.ExternalId = item.Id;
                participant.ProductRefId = item.ProductId;
                participant.Product = product;
                participant.ProductId = product?.Id;
                participant.Puid = item.Puid;
                participant.UniqueId = item.UniqueId;
                participant.SerialNumber = item.SerialNumber;
                participant.HardwareProgramRefId = item.HardwareProgramId;
                participant.ApplicationRefId = item.ApplicationIds.FirstOrDefault();
                participant.ApplicationRefIds = item.ApplicationIds.ToList();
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
                foreach (var channel in item.Channels)
                    participant.Channels.Add(new KnxChannel
                    {
                        ExternalId = channel.Id, Name = channel.Name, Number = channel.Number
                    });
                foreach (var obj in item.Objects)
                {
                    var channel = participant.Channels.FirstOrDefault(c => c.ExternalId == obj.ChannelId);
                    var mapped = new KnxComObject
                    {
                        InstallationId = installation.Id, ParticipantId = participant.Id, Channel = channel,
                        ChannelId = channel?.Id, ExternalId = obj.Id, Number = obj.Number, Name = obj.Name,
                        FunctionText = obj.FunctionText, BitLength = obj.BitLength, Communication = obj.Communication,
                        Read = obj.Read, Write = obj.Write, Transmit = obj.Transmit, Update = obj.Update,
                        ReadOnInit = obj.ReadOnInit, DatapointTypes = MapTypes(obj.DatapointTypes)
                    };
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
                project.Items.Add(MapSpace(space, project, devices, installation, groups, types, site.Id));
            foreach (var unassigned in devices.Values)
                project.Items.Add(unassigned);
        }
        if (project.KnxInstallations.Count == 0)
            project.KnxInstallations.Add(new KnxInstallation { Name = "KNX", ProjectId = project.Id });
        return project;
    }

    private static List<KnxDpt> MapTypes(IEnumerable<EtsDatapointType> types) =>
        types.Select(t => new KnxDpt { Main = t.Main, Sub = t.Sub }).ToList();

    private static void Localize(Project project, EtsProject source, List<EtsImportMapping> mappings,
        IReadOnlyList<EtsImportMapping> known)
    {
        var previous = known.Where(m => m.EntityType is "Application" or "Product")
            .GroupBy(m => (m.EntityType, m.ExternalId)).ToDictionary(g => g.Key, g => g.First().EntityId);
        void Add(string type, Guid id, Guid parent, string? external, string kind = "ExternalId")
        {
            if (string.IsNullOrWhiteSpace(external)) return;
            mappings.Add(new EtsImportMapping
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
        project.Number = project.Id.ToString("N");
        if (project.Name == source.Id) project.Name = "KNX";
        var applications = new Dictionary<string, string>();
        foreach (var app in project.KnxApplications)
        {
            Add("Application", app.Id, project.Id, app.ExternalId);
            var local = previous.GetValueOrDefault(("Application", app.ExternalId), app.Id).ToString();
            applications.Add(app.ExternalId, local);
            if (app.Name == app.ExternalId) app.Name = null;
            app.ExternalId = local;
            app.MaskVersion = null;
        }
        string Application(string key)
        {
            if (!applications.TryGetValue(key, out var local))
                applications[key] = local = $"unresolved/{applications.Count}";
            return local;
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
                local = product.ExternalId + "/" + programsByProduct.GetValueOrDefault(product.Id);
                programsByProduct[product.Id] = programsByProduct.GetValueOrDefault(product.Id) + 1;
                programs[(product.Id, key)] = local;
            }
            return local;
        }
        var products = source.Products.ToDictionary(p => p.Id);
        foreach (var product in project.KnxProducts)
        {
            var original = products[product.ExternalId];
            Add("Product", product.Id, project.Id, product.ExternalId);
            if (product.Name == product.ExternalId) product.Name = null;
            product.ExternalId = previous.GetValueOrDefault(("Product", product.ExternalId), product.Id).ToString();
            product.HardwareRefId = product.ManufacturerRefId = null;
            product.HardwareProgramsJson = JsonSerializer.Serialize((original.Hardware?.Programs ?? [])
                .Select(p => new EtsHardwareProgram(Program(product, p.Id)!, null, p.ApplicationIds.Select(Application).ToArray())));
            product.CatalogItemsJson = JsonSerializer.Serialize(original.CatalogItems.Select((c, i) =>
                c with { Id = i.ToString(), HardwareProgramId = Program(product, c.HardwareProgramId) }));
        }

        void Space(ProjectItem item)
        {
            if (item is Device) return;
            Add("Space", item.Id, project.Id, item.EtsSpaceKey, "EtsSpaceKey");
            item.EtsSpaceKey = null;
            foreach (var child in item.Children) Space(child);
        }
        foreach (var root in project.Items) Space(root);

        foreach (var site in project.KnxInstallations)
        {
            Add("Site", site.Id, project.Id, site.ExternalId);
            site.DefaultLineRefId = site.Areas.SelectMany(a => a.Lines)
                .FirstOrDefault(l => site.DefaultLineRefId != null && l.ExternalId == site.DefaultLineRefId)?.Id.ToString();
            site.ExternalId = null;
            foreach (var area in site.Areas)
            {
                Topology("Area", area.Id, site.Id, area.ExternalId, area.Puid);
                area.ExternalId = area.Puid = null;
                foreach (var line in area.Lines)
                {
                    Topology("Line", line.Id, area.Id, line.ExternalId, line.Puid);
                    line.ExternalId = line.Puid = line.MediumRefId = null;
                    foreach (var segment in line.Segments)
                    {
                        Topology("Segment", segment.Id, line.Id, segment.ExternalId, segment.Puid);
                        segment.ExternalId = segment.Puid = segment.MediumRefId = null;
                    }
                }
            }
            foreach (var participant in site.Participants)
            {
                if (!string.IsNullOrWhiteSpace(participant.ExternalId))
                {
                    Add("Participant", participant.Id, site.Id, participant.ExternalId);
                    Add("ParticipantUnique", participant.Id, site.Id, participant.UniqueId, "UniqueId");
                }
                else if (!string.IsNullOrWhiteSpace(participant.UniqueId))
                    Add("Participant", participant.Id, site.Id, participant.UniqueId, "UniqueId");
                else Add("Participant", participant.Id, site.Id, participant.Puid, "Puid");
                if (participant.Device.Name == participant.ExternalId) participant.Device.Name = "KNX";
                participant.ExternalId = participant.Puid = participant.UniqueId = null;
                participant.ProductRefId = participant.Product?.ExternalId;
                participant.HardwareProgramRefId = Program(participant.Product, participant.HardwareProgramRefId);
                participant.ApplicationRefIds = participant.ApplicationRefIds.Select(Application).ToList();
                participant.ApplicationRefId = participant.ApplicationRefIds.FirstOrDefault();
                foreach (var channel in participant.Channels)
                {
                    Add("Channel", channel.Id, participant.Id, channel.ExternalId);
                    channel.ExternalId = null;
                }
                foreach (var obj in participant.Objects)
                {
                    Add("Object", obj.Id, participant.Id, obj.ExternalId);
                    obj.ExternalId = null;
                }
            }
            foreach (var address in site.GroupAddresses)
            {
                Add("Address", address.Id, site.Id, address.ExternalId);
                address.ExternalId = null;
            }
            foreach (var range in site.GroupRanges)
            {
                Add("Range", range.Id, site.Id, range.ExternalId);
                range.ExternalId = null;
            }
            foreach (var type in site.FunctionTypes)
            {
                Add("FunctionType", type.Id, site.Id, type.ExternalId);
                if (type.Name == type.ExternalId) type.Name = null;
                type.ExternalId = type.Id.ToString();
            }
            foreach (var function in site.Functions)
            {
                Add("Function", function.Id, site.Id, function.ExternalId);
                if (function.Name == function.ExternalId) function.Name = function.Kind;
                function.ExternalId = null;
            }
        }
    }

    private static Dictionary<string, KnxGroupAddress> MapGroups(EtsInstallation site, KnxInstallation installation)
    {
        var ranges = new Dictionary<string, KnxGroupRange>();
        foreach (var source in site.GroupRanges)
        {
            var range = new KnxGroupRange
            {
                InstallationId = installation.Id, ExternalId = source.Id, Name = source.Name,
                Start = source.Start, End = source.End, SortOrder = source.SortOrder,
                Parent = source.ParentId == null ? null : ranges[source.ParentId]
            };
            ranges.Add(source.Id, range);
            installation.GroupRanges.Add(range);
        }
        foreach (var source in site.GroupAddresses)
            installation.GroupAddresses.Add(new KnxGroupAddress
            {
                InstallationId = installation.Id, ExternalId = source.Id, Name = source.Name,
                Address = new KnxGroupAddressValue(source.Address), Description = source.Description,
                Range = source.RangeId == null ? null : ranges[source.RangeId],
                DatapointTypes = MapTypes(source.DatapointTypes)
            });
        return installation.GroupAddresses.ToDictionary(a => a.ExternalId);
    }

    private static void MapTopology(EtsInstallation source, KnxInstallation installation)
    {
        foreach (var a in source.Areas)
        {
            var area = new KnxArea
            {
                InstallationId = installation.Id, Number = a.Number, ExternalId = a.Id,
                Puid = a.Puid, Name = a.Name, Description = a.Description, Comment = a.Comment
            };
            installation.Areas.Add(area);
            foreach (var l in a.Lines)
            {
                var line = new KnxLine
                {
                    InstallationId = installation.Id, AreaId = area.Id, Area = area,
                    Number = l.Number, ExternalId = l.Id, Name = l.Name, Puid = l.Puid,
                    Description = l.Description, Comment = l.Comment, Medium = l.Medium,
                    MediumRefId = l.MediumId, DomainAddress = l.DomainAddress
                };
                area.Lines.Add(line);
                foreach (var s in l.Segments)
                    line.Segments.Add(new KnxSegment
                    {
                        LineId = line.Id, Number = s.Number, ExternalId = s.Id, Name = s.Name,
                        Puid = s.Puid, Description = s.Description, Comment = s.Comment,
                        MediumRefId = s.MediumId, Medium = s.Medium, DomainAddress = s.DomainAddress
                    });
            }
        }
    }

    private static ProjectItem MapSpace(EtsSpace space, Project project, Dictionary<string, Device> devices,
        KnxInstallation installation, Dictionary<string, KnxGroupAddress> groups,
        Dictionary<string, KnxFunctionType> types, string path)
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
        item.EtsSpaceKey = space.Id == null ? path + "/~" + space.Kind + "/" + Uri.EscapeDataString(space.Name)
            : installation.ExternalId + "/" + space.Id;
        foreach (var source in space.Functions)
        {
            KnxFunctionType? type = null;
            if (source.Type is { } definition && !types.TryGetValue(definition.Id, out type))
            {
                type = new KnxFunctionType
                {
                    InstallationId = installation.Id, ExternalId = definition.Id, Name = definition.Name
                };
                types.Add(definition.Id, type);
                installation.FunctionTypes.Add(type);
            }
            var function = new BuildingFunction
            {
                ProjectId = project.Id, InstallationId = installation.Id, LocationId = item.Id,
                ExternalId = source.Id, Name = source.Name, Status = FunctionStatus.Suggested
            };
            function.AssignType(type);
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
            item.Children.Add(MapSpace(child, project, devices, installation, groups, types, item.EtsSpaceKey));
        foreach (var id in space.DeviceIds)
        {
            item.Children.Add(devices[id]);
            devices.Remove(id);
        }
        return item;
    }
}
