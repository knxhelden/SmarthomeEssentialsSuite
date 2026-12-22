using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KnxHelden.SHES.OpenHab;

/// <summary>Generates an in-memory configuration without reading or writing files.</summary>
public interface IConfigurationGenerator
{
    Configuration Generate(GenerationRequest request);
}

/// <summary>Builds the device and its channels for the selected target version.</summary>
public interface IThingGenerator
{
    KnxThing Generate(GenerationRequest request);
}

/// <summary>Links switch items to channels on the requested device.</summary>
public interface IItemGenerator
{
    IReadOnlyList<SwitchItem> Generate(GenerationRequest request);
}

/// <summary>Associates mapped items with existing location groups.</summary>
public interface ISemanticModelGenerator
{
    IReadOnlyList<GroupMembership> Generate(GenerationRequest request);
}

internal sealed class ConfigurationGenerator(IThingGenerator things, IItemGenerator items,
    ISemanticModelGenerator semantics) : IConfigurationGenerator
{
    public Configuration Generate(GenerationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.TargetVersion);
        ArgumentNullException.ThrowIfNull(request.Switches);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BridgeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DeviceId);

        var channels = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mapping in request.Switches)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(mapping.ChannelId);
            ArgumentException.ThrowIfNullOrWhiteSpace(mapping.ItemName);
            ArgumentException.ThrowIfNullOrWhiteSpace(mapping.CommandAddress);
            if (!channels.Add(mapping.ChannelId) || !names.Add(mapping.ItemName))
                throw new ArgumentException("Channel IDs and item names must be unique within the request.", nameof(request));
        }

        return new(request.TargetVersion, things.Generate(request), items.Generate(request), semantics.Generate(request));
    }
}

internal sealed class ThingGenerator : IThingGenerator
{
    public KnxThing Generate(GenerationRequest request) =>
        new(request.BridgeId, request.DeviceId, request.Switches.Select(mapping =>
            new SwitchChannel(mapping.ChannelId, mapping.CommandAddress, mapping.StateAddress)).ToArray());
}

internal sealed class ItemGenerator : IItemGenerator
{
    public IReadOnlyList<SwitchItem> Generate(GenerationRequest request) =>
        request.Switches.Select(mapping => new SwitchItem(mapping.ItemName, mapping.Label,
            $"knx:device:{request.BridgeId}:{request.DeviceId}:{mapping.ChannelId}")).ToArray();
}

internal sealed class SemanticModelGenerator : ISemanticModelGenerator
{
    public IReadOnlyList<GroupMembership> Generate(GenerationRequest request) =>
        request.Switches.Where(mapping => !string.IsNullOrWhiteSpace(mapping.LocationGroup))
            .Select(mapping => new GroupMembership(mapping.ItemName, mapping.LocationGroup!)).ToArray();
}

public static class ServiceCollectionExtensions
{
    /// <summary>Registers stateless generators and preserves previously registered implementations.</summary>
    public static IServiceCollection AddOpenHab(this IServiceCollection services)
    {
        services.TryAddSingleton<IThingGenerator, ThingGenerator>();
        services.TryAddSingleton<IItemGenerator, ItemGenerator>();
        services.TryAddSingleton<ISemanticModelGenerator, SemanticModelGenerator>();
        services.TryAddSingleton<IConfigurationGenerator, ConfigurationGenerator>();
        return services;
    }
}
