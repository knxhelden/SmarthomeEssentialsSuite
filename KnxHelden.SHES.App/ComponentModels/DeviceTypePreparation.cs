using System;
using System.Collections.Generic;
using System.Linq;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Data.Repositories.ProjectItems;

namespace KnxHelden.SHES.App.ComponentModels;

public enum MappingStatus { Open, Uncertain, Assigned }

public sealed record MappingDevice(Guid Id, string Address, string Manufacturer, string OrderNumber,
    string Name, MappingStatus Status, bool Reviewed, DeviceType CurrentType, bool IsManual,
    DeviceTypeSource? CurrentSource = null);

public sealed record MappingScope(int Total, int Reviewed, IReadOnlyList<MappingDevice> Selected);

public sealed record DeviceTypePreparation(Guid ProjectId, StructureSelection Selection)
{
    public void ApplySelected(IProjectItemRepository repository, DeviceMappingReview review)
    {
        var items = Selection.Devices.Select(d => d.Item).Append(Selection.Location!)
            .DistinctBy(i => i.Id).ToDictionary(i => i.Id);
        var updates = review.Rows.Where(r => r.HasChange || (r.Selected && r.CanSelect)).Select(row =>
        {
            var device = row.Device;
            if (!items.TryGetValue(device.Id, out var item) || item.entity is not Device)
                throw new InvalidOperationException();
            if (row.HasChange)
                return new DeviceTypeUpdate(device.Id, device.CurrentType, device.CurrentSource,
                    row.Target!.Type, DeviceTypeSource.Manual, null);
            var proposal = row.Comparison.Proposal;
            return new DeviceTypeUpdate(device.Id, device.CurrentType, device.CurrentSource,
                proposal.Type, proposal.Source, proposal.Confidence);
        }).ToArray();
        repository.ApplyDeviceTypes(ProjectId, updates);
        foreach (var update in updates)
        {
            var item = items[update.Id];
            var device = (Device)item.entity;
            device.TypeSource = update.Source;
            device.TypeConfidence = update.Confidence;
            device.TypeStatus = DeviceTypeStatus.Matched;
            item.DeviceDetails.Type = update.Type;
        }
    }

    public IReadOnlyList<MappingDevice> Collect()
    {
        var devices = new List<MappingDevice>();
        var seen = new HashSet<Guid>();
        void Visit(ObservableProjectItem item)
        {
            if (item.entity.EtsInactive || (item.entity.ProjectId != ProjectId && item.entity.ProjectId != Guid.Empty)
                || !seen.Add(item.Id)) return;
            if (item.entity is Device device)
            {
                var product = device.KnxParticipants.FirstOrDefault(p => p.ProjectId == ProjectId && p.Product != null)?.Product;
                var address = item.DeviceDetails.PhysicalAddress;
                var status = Classify(device);
                var reviewed = status == MappingStatus.Assigned && device.TypeSource is not (null or DeviceTypeSource.None);
                devices.Add(new(device.Id, string.IsNullOrWhiteSpace(address) ? "–" : address,
                    device.Manufacturer?.Name ?? product?.ManufacturerName ?? "–",
                    device.OrderNumber ?? product?.OrderNumber ?? "–", item.Name, status, reviewed,
                    device.Type, device.TypeSource == DeviceTypeSource.Manual, device.TypeSource));
            }
            foreach (var child in item.Children) Visit(child);
        }
        Visit(Selection.Location!);
        return devices;
    }

    public static MappingScope Filter(IReadOnlyList<MappingDevice> devices, bool includeAssigned = false) =>
        new(devices.Count, devices.Count(d => d.Reviewed),
            includeAssigned ? devices : devices.Where(d => d.Status != MappingStatus.Assigned).ToArray());

    private static MappingStatus Classify(Device device) => device switch
    {
        { TypeSource: DeviceTypeSource.Manual } => MappingStatus.Assigned,
        { TypeStatus: DeviceTypeStatus.Ambiguous } => MappingStatus.Uncertain,
        { Type: DeviceType.Unknown } => MappingStatus.Open,
        { TypeSource: null or DeviceTypeSource.None } => MappingStatus.Assigned,
        { TypeConfidence: DeviceTypeConfidence.High } => MappingStatus.Assigned,
        _ => MappingStatus.Uncertain
    };

    public static DeviceTypePreparation? Create(ObservableProject? project, StructureSelection selection) =>
        project != null && selection.Location?.entity.ProjectId == project.Id
            ? new(project.Id, selection) : null;
}
