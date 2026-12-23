namespace KnxHelden.SHES.Models.Enumerations;

// Persisted values. The resolver evaluates sources in ascending order.
public enum DeviceTypeSource
{
    None = 0,
    Manual = 1,
    PersonalCatalog = 2,
    OfficialCatalog = 3,
    Hardware = 4,
    Text = 5,
    CommunicationObjects = 6
}

public enum DeviceTypeConfidence { None = 0, Low = 1, High = 2 }
public enum DeviceTypeStatus { NoMatch = 0, Matched = 1, Ambiguous = 2 }
