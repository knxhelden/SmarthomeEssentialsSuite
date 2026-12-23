#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using System.Collections.Generic;

namespace KnxHelden.SHES.Services.Knx;

internal static class KnxProjectMapper
{
    internal static Project Map(EtsProject source, IReadOnlyList<Manufacturer>? existing = null)
    {
        var project = new Project { Number = source.Id, Name = source.Name };
        var products = source.Products.ToDictionary(p => p.Id, p => new KnxProductInfo
        {
            ProjectId = project.Id, ExternalId = p.Id, Name = p.Name, OrderNumber = p.OrderNumber,
            ManufacturerRefId = p.ManufacturerId, ManufacturerName = p.ManufacturerName,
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

        var typeResolver = new KnxDeviceTypeResolver();
        var etsProducts = source.Products.ToDictionary(p => p.Id);
        var applications = source.Applications.ToDictionary(a => a.Id);
        var manufacturers = new ManufacturerLookup(existing ?? []);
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
                etsProducts.TryGetValue(item.ProductId ?? "", out var etsProduct);
                var resolution = typeResolver.Resolve(new(item, etsProduct, applications));
                var device = new Device
                {
                    Type = resolution.Type, TypeSource = resolution.Source,
                    TypeConfidence = resolution.Confidence, TypeStatus = resolution.Status,
                    ProjectId = project.Id, BusType = BusType.Knx, Name = item.Name,
                    Comment = item.Comment, Description = item.Description,
                    OrderNumber = item.OrderNumber, IsRailMounted = product?.IsRailMounted == true
                };
                if (product != null) manufacturers.Assign(device, product);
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

    private sealed class ManufacturerLookup(IReadOnlyList<Manufacturer> existing)
    {
        private readonly Dictionary<string, Manufacturer> created = new();

        public void Assign(Device device, KnxProductInfo product)
        {
            if (product.ManufacturerRefId is not string key) return;
            var match = existing.FirstOrDefault(m => m.KnxRefId == key);
            if (match == null && product.ManufacturerName != null)
            {
                var byName = existing.Where(m => m.KnxRefId == null && string.Equals(m.Name,
                    product.ManufacturerName, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                if (byName.Count == 1) match = byName[0];
            }
            if (match != null)
            {
                // Existing rows must not be added again when EF attaches the new project.
                device.ManufacturerId = match.Id;
                return;
            }
            if (product.ManufacturerName == null) return;
            if (!created.TryGetValue(key, out var manufacturer))
                created[key] = manufacturer = new Manufacturer { Name = product.ManufacturerName, KnxRefId = key };
            device.Manufacturer = manufacturer;
            device.ManufacturerId = manufacturer.Id;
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
        item.Name = space.Name;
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
