using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed record MappingComparison(MappingDevice Device, DeviceTypeResolution Proposal,
    IReadOnlyList<KnxDeviceTypeSuggestion> Participants)
{
    internal static MappingComparison Create(MappingDevice device, IEnumerable<KnxDeviceTypeSuggestion> results)
    {
        var participants = results.ToArray();
        var matches = participants.Select(r => r.Recommendation)
            .Where(r => r.Status != DeviceTypeStatus.NoMatch).OrderBy(r => r.Confidence).ToArray();
        if (matches.Any(r => r.Status == DeviceTypeStatus.Ambiguous) ||
            matches.Select(r => r.Type).Distinct().Skip(1).Any())
            return new(device, new(DeviceType.Unknown, DeviceTypeSource.None,
                DeviceTypeConfidence.None, DeviceTypeStatus.Ambiguous), participants);

        return new(device, matches.FirstOrDefault() ?? new(DeviceType.Unknown, DeviceTypeSource.None,
            DeviceTypeConfidence.None, DeviceTypeStatus.NoMatch), participants);
    }
}

// One dialog owns a run. Start and cancel are called on its UI thread.
public sealed class DeviceMappingRun
{
    private CancellationTokenSource? active;
    public bool IsRunning => active != null;
    public IReadOnlyList<MappingComparison> Results { get; private set; } = [];

    public void Cancel() => active?.Cancel();

    public async Task StartAsync(IReadOnlyList<MappingDevice> devices,
        Func<Guid[], CancellationToken, IProgress<DeviceDetectionProgress>, Task<IReadOnlyList<KnxDeviceTypeSuggestion>>> detect,
        Action<DeviceDetectionProgress> report)
    {
        if (IsRunning) throw new InvalidOperationException();
        Results = [];
        using var run = new CancellationTokenSource();
        active = run;
        var token = run.Token;
        var progress = new Progress<DeviceDetectionProgress>(value =>
        {
            if (active == run && !token.IsCancellationRequested) report(value);
        });
        try
        {
            var ids = devices.Select(d => d.Id).ToArray();
            // SQLite queries and the rule evaluation can run synchronously even in async APIs.
            var results = await Task.Run(async () =>
            {
                var suggestions = await detect(ids, token, progress).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var byDevice = suggestions.ToLookup(s => s.DeviceId);
                return devices.Select(d => MappingComparison.Create(d, byDevice[d.Id])).ToArray();
            }, token);
            token.ThrowIfCancellationRequested();
            Results = results;
        }
        finally { active = null; }
    }
}
