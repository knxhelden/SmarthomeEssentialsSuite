using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using System.Collections.Generic;

namespace KnxHelden.SHES.Services.Knx;

internal static class KnxProjectMapper
{
    internal static Project Map(EtsProject source)
    {
        var project = new Project { Number = source.Id, Name = source.Name };
        var installation = new KnxInstallation { Name = "KNX", ProjectId = project.Id };
        project.KnxInstallations.Add(installation);
        var devices = new Dictionary<string, Device>();
        foreach (var item in source.Devices)
        {
            var device = new Device
            {
                ProjectId = project.Id,
                BusType = BusType.Knx,
                Name = item.Name,
                Comment = item.Comment,
                Description = item.Description,
                OrderNumber = item.OrderNumber
            };
            var participant = installation.AddParticipant(device, item.Area, item.Line, item.Number);
            participant.ExternalId = item.Id;
            participant.ProductRefId = item.ProductId;
            devices.Add(item.Id, device);
        }

        foreach (var space in source.Spaces)
            project.Items.Add(MapSpace(space, project, devices));
        foreach (var unassigned in devices.Values)
            project.Items.Add(unassigned);
        return project;
    }

    private static ProjectItem MapSpace(EtsSpace space, Project project, Dictionary<string, Device> devices)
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
        foreach (var child in space.Children)
            item.Children.Add(MapSpace(child, project, devices));
        foreach (var id in space.DeviceIds)
        {
            item.Children.Add(devices[id]);
            devices.Remove(id);
        }
        return item;
    }
}
