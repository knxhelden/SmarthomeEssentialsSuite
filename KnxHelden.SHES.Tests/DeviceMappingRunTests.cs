using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class DeviceMappingRunTests
{
    private static readonly MappingDevice Manual = new(Guid.NewGuid(), "1.1.1", "Manufacturer", "123",
        "Device", MappingStatus.Assigned, true, DeviceType.Unknown, true);

    private static KnxDeviceTypeSuggestion Match(DeviceType type) =>
        new(Manual.Id, Guid.NewGuid(), new(type, DeviceTypeSource.Text, DeviceTypeConfidence.High,
            DeviceTypeStatus.Matched), DeviceTypeDataIssue.None);

    [TestMethod]
    public async Task CancellationDiscardsLateResultsAndAllowsRestart()
    {
        var run = new DeviceMappingRun();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = run.StartAsync([Manual], async (_, _, _) =>
        {
            started.SetResult();
            await release.Task;
            return [Match(DeviceType.Switch)];
        }, _ => { });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(run.IsRunning);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            run.StartAsync([Manual], (_, _, _) => throw new AssertFailedException(), _ => { }));
        run.Cancel();
        release.SetResult();
        await Assert.ThrowsAsync<OperationCanceledException>(() => task);
        Assert.IsFalse(run.IsRunning);
        Assert.IsEmpty(run.Results);

        await run.StartAsync([Manual], (ids, _, _) =>
        {
            CollectionAssert.AreEqual(new[] { Manual.Id }, ids);
            return Task.FromResult<IReadOnlyList<KnxDeviceTypeSuggestion>>([Match(DeviceType.Switch)]);
        }, _ => { });
        Assert.AreEqual(DeviceType.Unknown, run.Results[0].Device.CurrentType);
        Assert.IsTrue(run.Results[0].Device.IsManual);
        Assert.AreEqual(DeviceType.Switch, run.Results[0].Proposal.Type);
    }

    [TestMethod]
    public async Task FailureAllowsRetryAndKeepsConflictingAndMissingEvidenceSeparate()
    {
        var run = new DeviceMappingRun();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            run.StartAsync([Manual], (_, _, _) => throw new InvalidOperationException(), _ => { }));
        Assert.IsFalse(run.IsRunning);
        Assert.IsEmpty(run.Results);
        await run.StartAsync([Manual, Manual with { Id = Guid.NewGuid() }], (_, _, _) =>
            Task.FromResult<IReadOnlyList<KnxDeviceTypeSuggestion>>(
                [Match(DeviceType.Switch), Match(DeviceType.DimmingActuator)]), _ => { });
        Assert.AreEqual(DeviceTypeStatus.Ambiguous, run.Results[0].Proposal.Status);
        Assert.AreEqual(DeviceTypeStatus.NoMatch, run.Results[1].Proposal.Status);
    }
}

public sealed partial class EtsProjectReaderTests
{
    private sealed class ProgressCollector : IProgress<DeviceDetectionProgress>
    {
        public List<DeviceDetectionProgress> Reports { get; } = [];
        public void Report(DeviceDetectionProgress value) => Reports.Add(value);
    }

    [TestMethod]
    public async Task ProgressCountsSelectedDevicesOnceEvenWithoutAParticipant()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var project = await InsertRevision(db, ReadRevision());
        var id = (await db.Devices.SingleAsync()).Id;
        var missing = Guid.NewGuid();
        var progress = new ProgressCollector();
        var service = new KnxDeviceTypeSuggestionService(db);
        await service.SuggestAsync(project, [missing, id, id], progress: progress);
        CollectionAssert.AreEqual(new DeviceDetectionProgress[]
        {
            new(0, 2, missing), new(1, 2, id), new(2, 2, null)
        }, progress.Reports);
    }
}
