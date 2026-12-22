using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;

namespace KnxHelden.SHES.Data.Repositories;

public sealed class GroupAddressNode(Guid id, string name, string description, string number = null) : ObservableObject
{
    internal Guid Id => id;
    public string Name { get; private set; } = name;
    public string Description { get; private set; } = description;
    public string Label => string.IsNullOrEmpty(Name) ? number ?? "—" :
        number == null ? Name : $"{number}  {Name}";
    public bool IsMainGroup { get; init; }
    public bool IsAddress => number != null;
    public List<GroupAddressNode> Children { get; } = [];
    public List<GroupAddressNode> MiddleGroups => Children.FindAll(child => !child.IsAddress && !child.IsMainGroup);
    public List<GroupAddressNode> GroupAddresses => Children.FindAll(child => child.IsAddress);
    public List<string> Associations { get; } = [];

    internal void Update(string newName, string newDescription)
    {
        Name = newName;
        Description = newDescription;
        OnPropertyChanged(nameof(Label));
    }
}

public sealed class GroupAddressRepository(ShesDbContext db)
{
    public List<GroupAddressNode> Load(Guid projectId)
    {
        var ranges = db.KnxGroupRanges.Where(r => r.Installation.ProjectId == projectId)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Start)
            .Select(r => new { r.Id, r.ParentId, r.Name, r.Description }).ToList();
        var nodes = ranges.ToDictionary(r => r.Id, r => new GroupAddressNode(r.Id, r.Name, r.Description) { IsMainGroup = r.ParentId == null });
        var roots = new List<GroupAddressNode>();
        List<GroupAddressNode> ChildrenOf(Guid? parent) =>
            parent.HasValue ? nodes[parent.Value].Children : roots;

        foreach (var range in ranges)
            ChildrenOf(range.ParentId).Add(nodes[range.Id]);

        var addresses = db.KnxGroupAddresses.Where(a => a.Installation.ProjectId == projectId)
            .OrderBy(a => a.Address)
            .Select(a => new { a.Id, a.RangeId, a.Name, a.Description, a.Address, a.Installation.AddressStyle });
        foreach (var address in addresses)
        {
            var node = new GroupAddressNode(address.Id, address.Name, address.Description,
                address.Address.Format(address.AddressStyle));
            ChildrenOf(address.RangeId).Add(node);
            nodes.Add(address.Id, node);
        }

        var links = db.KnxAssociations.Where(l => l.GroupAddress.Installation.ProjectId == projectId)
            .OrderBy(l => l.SortOrder)
            .Select(l => new { l.GroupAddressId, Device = l.ComObject.Participant.Device.Name,
                l.ComObject.Number, l.ComObject.Name, l.ComObject.FunctionText });
        foreach (var link in links)
            nodes[link.GroupAddressId].Associations.Add(
                $"{link.Device}  #{link.Number}  {link.Name}  {link.FunctionText}".Trim());
        return roots;
    }

    public void Save(GroupAddressNode node, string name, string description)
    {
        if ((node.Name ?? "") == name && (node.Description ?? "") == description) return;
        var count = node.IsAddress
            ? db.KnxGroupAddresses.Where(a => a.Id == node.Id)
                .ExecuteUpdate(s => s.SetProperty(a => a.Name, name).SetProperty(a => a.Description, description))
            : db.KnxGroupRanges.Where(r => r.Id == node.Id)
                .ExecuteUpdate(s => s.SetProperty(r => r.Name, name).SetProperty(r => r.Description, description));
        if (count != 1) throw new DbUpdateConcurrencyException();
        node.Update(name, description);
    }
}
