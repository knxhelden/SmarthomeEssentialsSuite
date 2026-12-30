#nullable enable
using System;

namespace KnxHelden.SHES.Data;

// Local import metadata. The Project row holds the source project ID once.
// ParentId is the local scope of an ETS identifier, not the current room of a device.
public class EtsImportMapping
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid EntityId { get; set; }
    public Guid ParentId { get; set; }
    public required string EntityType { get; set; }
    public required string KeyKind { get; set; }
    public required string ExternalId { get; set; }
}
