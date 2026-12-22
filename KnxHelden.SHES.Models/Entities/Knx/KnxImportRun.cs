using System;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Entities.Knx;

public class KnxImportRun : EntityBase
{
    public Guid ProjectId { get; set; }
    public int Revision { get; set; }
    public DateTime ImportedUtc { get; set; }
    [Required] public string SourceId { get; set; }
    [Required] public string SourceName { get; set; }
    [Required] public string FileHash { get; set; }
    public int SchemaVersion { get; set; }
    public bool FullImport { get; set; }
    public int WarningCount { get; set; }
    [Required] public string Manifest { get; set; }
    [Required] public string Summary { get; set; }
}
