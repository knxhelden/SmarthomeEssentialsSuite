using System.Collections.Generic;
using System.Linq;
using KnxHelden.SHES.Data.Repositories;

namespace KnxHelden.SHES.App.ComponentModels;

internal sealed record GroupAddressDetails(GroupAddressNode Node, string HeaderKey, object Rows)
{
    public static GroupAddressDetails? FromSelection(IEnumerable<object> addedItems)
    {
        // In single-selection mode an empty addition clears the details.
        if (addedItems.FirstOrDefault() is not GroupAddressNode node) return null;
        if (node.IsAddress) return new(node, "GroupAddresses_Associations", node.Associations);
        return node.IsMainGroup
            ? new(node, "GroupAddresses_Middle", node.MiddleGroups)
            : new(node, "AppNavigation_GroupAddresses/Content", node.GroupAddresses);
    }
}
