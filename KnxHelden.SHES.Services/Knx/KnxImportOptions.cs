namespace KnxHelden.SHES.Services.Knx
{
    public class KnxImportOptions
    {
        public required string ProjectNumber { get; init; }

        public static bool IsValidNumber(string number) => number?.Trim().Length is >= 3 and <= 12;

        public bool ImportStructure { get; set; } = true;

        public bool ImportDevices { get; set; } = true;
    }
}
