using KnxHelden.SHES.Models.Observables;
using System.Collections.Generic;
using KnxHelden.SHES.Knx;

namespace KnxHelden.SHES.Services.Knx
{
    public class KnxImportData
    {
        public KnxAnalysis Analysis { get; set; } = KnxAnalysis.Empty;

        public EtsProject Source { get; set; }

        public ObservableProject Project { get; set; }

        public IReadOnlyList<EtsWarning> Warnings { get; set; } = [];

        public List<KnxProduct> Products { get; set; } = new List<KnxProduct>();
    }

    public class KnxProduct
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public string OrderNumber { get; set; }

        public override string ToString()
        {
            return $"{Name}";
        }
    }
}
