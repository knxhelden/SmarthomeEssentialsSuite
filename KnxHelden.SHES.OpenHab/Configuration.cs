namespace KnxHelden.SHES.OpenHab;

/// <summary>One device on an existing bridge. The caller supplies stable identifiers.</summary>
public sealed record GenerationRequest(Version TargetVersion, string BridgeId, string DeviceId,
    IReadOnlyList<SwitchMapping> Switches);

public sealed record SwitchMapping(string ChannelId, string ItemName, string Label,
    string CommandAddress, string? StateAddress = null, string? LocationGroup = null);

public sealed record Configuration(Version TargetVersion, KnxThing Thing,
    IReadOnlyList<SwitchItem> Items, IReadOnlyList<GroupMembership> SemanticModel);

public sealed record KnxThing(string BridgeId, string DeviceId, IReadOnlyList<SwitchChannel> Channels);
public sealed record SwitchChannel(string Id, string CommandAddress, string? StateAddress);
public sealed record SwitchItem(string Name, string Label, string ChannelUid);
public sealed record GroupMembership(string ItemName, string LocationGroup);
