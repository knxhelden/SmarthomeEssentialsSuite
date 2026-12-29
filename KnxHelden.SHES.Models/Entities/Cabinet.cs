using KnxHelden.SHES.Models.Attributes;

namespace KnxHelden.SHES.Models.Entities
{
    [ProjectItemInfo("Unterverteilung", "\U000F0F91")]
    [RestrictChildren(typeof(Device))]
    public class Cabinet : ProjectItem
    {
        public string OrderNumber { get; set; }
    }
}
