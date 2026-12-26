using System;
using System.Linq;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Data.Repositories.ProjectItems;
using KnxHelden.SHES.Models.Observables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class DeviceMappingReviewTests
{
    private static MappingComparison Example(string address = "1.1.10",
        DeviceTypeStatus status = DeviceTypeStatus.Matched, DeviceTypeConfidence confidence = DeviceTypeConfidence.High,
        DeviceType current = DeviceType.Unknown, bool manual = false, bool reviewed = false)
    {
        var device = new MappingDevice(Guid.NewGuid(), address, "Fabrik", "XYZ-42", "Küche",
            manual || current != DeviceType.Unknown ? MappingStatus.Assigned : MappingStatus.Open,
            reviewed || manual, current, manual);
        var proposal = new DeviceTypeResolution(status == DeviceTypeStatus.Matched
            ? DeviceType.DimmingActuator : DeviceType.Unknown, DeviceTypeSource.Text, confidence, status);
        return new(device, proposal);
    }

    private static DeviceMappingReview Review(params MappingComparison[] examples) =>
        new(examples, t => t == DeviceType.DimmingActuator ? "Dimmaktor" : t.ToString(), key => key);

    [TestMethod]
    public void BothStepsSortAllDeviceTypesByDisplayName()
    {
        var review = Review(Example(), Example(status: DeviceTypeStatus.NoMatch));
        foreach (var row in review.Rows)
        {
            var labels = row.Options.Select(o => o.Label).ToArray();
            CollectionAssert.AreEqual(labels.Order(StringComparer.CurrentCultureIgnoreCase).ToArray(), labels);
        }
    }

    [TestMethod]
    public void ManualAssignmentDefaultsToCurrentTypeAndAllowsExplicitUnknown()
    {
        var review = Review(Example(confidence: DeviceTypeConfidence.Low),
            Example(status: DeviceTypeStatus.Ambiguous), Example(status: DeviceTypeStatus.NoMatch),
            Example(current: DeviceType.Switch, reviewed: true), Example(manual: true));
        review.BeginRework();
        Assert.HasCount(5, review.Rework!);
        foreach (var row in review.Rework!) Assert.AreEqual(row.Device.CurrentType, row.Target.Type);
        Assert.AreEqual(0, review.PendingCount);
        var existing = review.Rows[3];
        existing.Target = existing.Options.Single(o => o.Type == DeviceType.BinaryInput);
        Assert.AreEqual(1, review.PendingCount);
        existing.Target = existing.Options.Single(o => o.Type == DeviceType.Unknown);
        Assert.AreEqual(1, review.PendingCount);
        existing.Target = existing.Options.Single(o => o.Type == existing.Device.CurrentType);
        Assert.AreEqual(0, review.PendingCount);
    }

    [TestMethod]
    public void AutomaticCorrectionsStayOutOfRework()
    {
        var review = Review(Example(), Example(confidence: DeviceTypeConfidence.Low),
            Example(current: DeviceType.Switch, reviewed: true));
        var row = review.ClearMatches.Single();
        Assert.IsTrue(row.UsesProposal);
        row.Target = row.Options.Single(o => o.Type == DeviceType.Switch);
        Assert.IsFalse(row.UsesProposal);
        Assert.AreEqual(1, review.PendingCount);
        review.BeginRework();
        CollectionAssert.AreEqual(review.Rows.Skip(1).ToArray(), review.Visible(""));
        Assert.AreEqual(DeviceType.Unknown, review.Rows[1].Target.Type);
        review.Rows[1].Target = row.Options.Single(o => o.Type == DeviceType.DimmingActuator);
        Assert.AreEqual(2, review.PendingCount);
        Assert.HasCount(2, review.Visible(""));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ExistingAssignmentsAreDirectlyEditableAndOnlyChangesArePending(bool manual)
    {
        var review = Review(Example(current: DeviceType.DimmingActuator, manual: manual));
        review.BeginRework();
        var row = review.Rework!.Single();
        Assert.AreEqual(DeviceType.DimmingActuator, row.Target.Type);
        Assert.AreEqual(0, review.PendingCount);
        row.Target = row.Options.Single(o => o.Type == DeviceType.Switch);
        Assert.AreEqual(1, review.PendingCount);
        Assert.IsFalse(row.UsesProposal);
        row.Target = row.Options.Single(o => o.Type == row.Device.CurrentType);
        Assert.AreEqual(0, review.PendingCount);
    }

    [TestMethod]
    public void ExplicitUnknownAndCorrectionsRemainManualAcrossSearchAndSort()
    {
        var review = Review(Example(), Example("1.1.2", DeviceTypeStatus.NoMatch));
        var unknown = review.Rows[1];
        Assert.IsFalse(unknown.UsesProposal);
        unknown.Target = unknown.Options.Single(o => o.Type == DeviceType.Unknown);
        Assert.AreEqual(DeviceType.Unknown, unknown.Target!.Type);
        Assert.IsFalse(unknown.HasChange);
        var row = review.Rows[0];
        row.Target = row.Options.Single(o => o.Type == DeviceType.SmokeAlarm);
        Assert.AreEqual(0, review.Rows.Count(r => r.UsesProposal && r.HasChange));
        Assert.AreEqual(DeviceType.SmokeAlarm, row.Target.Type);
        review.Sort(ReviewColumn.Address);
        Assert.AreSame(unknown, review.Visible("")[0]);
        review.Sort(ReviewColumn.Address);
        Assert.AreSame(row, review.Visible("")[0]);
        Assert.AreSame(row, review.Visible(" smokealarm ").Single());
        Assert.IsEmpty(review.Visible("missing"));
        Assert.AreEqual(0, review.Rows.Count(r => r.UsesProposal && r.HasChange));
        Assert.IsEmpty(review.Visible("dimmAKTOR"));
    }

    [TestMethod]
    public void AllColumnsUseSearchableDisplayValuesAndSupportBothSortDirections()
    {
        var review = Review(Example(), Example("1.1.2", DeviceTypeStatus.Ambiguous));
        foreach (var column in Enum.GetValues<ReviewColumn>())
        {
            var value = review.Rows[0].Cell(column);
            Assert.IsFalse(string.IsNullOrEmpty(value));
            CollectionAssert.Contains(review.Visible(value), review.Rows[0]);
            review.Sort(column);
            Assert.IsFalse(review.Descending);
            Assert.HasCount(2, review.Visible(""));
            review.Sort(column);
            Assert.IsTrue(review.Descending);
            Assert.HasCount(2, review.Visible(""));
        }
    }
}

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async System.Threading.Tasks.Task ClearSelectionPersistsOnlyOnCompletion()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projectId = await InsertRevision(db, ReadRevision());
        db.ChangeTracker.Clear();
        var item = new ObservableProjectItem(await db.Devices.SingleAsync());
        var preparation = new DeviceTypePreparation(projectId, new StructureSelection(item));
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var device = preparation.Collect().Single();
        var proposal = new DeviceTypeResolution(DeviceType.Switch, DeviceTypeSource.Text,
            DeviceTypeConfidence.High, DeviceTypeStatus.Matched);
        var review = new DeviceMappingReview([new MappingComparison(device, proposal)],
            t => t.ToString(), k => k);
        review.BeginRework();
        Assert.HasCount(0, review.Visible(""));
        var update = new DeviceTypeUpdate(device.Id, device.CurrentType, device.CurrentSource,
            proposal.Type, proposal.Source, proposal.Confidence);
        Assert.ThrowsExactly<DbUpdateConcurrencyException>(() =>
            repository.ApplyDeviceTypes(projectId, [update, update with { Id = Guid.NewGuid() }]));
        Assert.AreEqual(DeviceType.Unknown, (await db.Devices.AsNoTracking().SingleAsync()).Type);
        preparation.ApplySelected(repository, review);
        var saved = await db.Devices.AsNoTracking().SingleAsync();
        Assert.AreEqual(proposal.Type, saved.Type);
        Assert.AreEqual(proposal.Source, saved.TypeSource);
        Assert.AreEqual(proposal.Confidence, saved.TypeConfidence);
        Assert.AreEqual(saved.Type, item.DeviceDetails.Type);
    }

    [TestMethod]
    public async System.Threading.Tasks.Task TargetChangesAreStagedUntilApply()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var projectId = await InsertRevision(db, ReadRevision());
        db.ChangeTracker.Clear();
        var item = new ObservableProjectItem(await db.Devices.SingleAsync());
        var preparation = new DeviceTypePreparation(projectId, new StructureSelection(item));
        var repository = new ProjectItemRepository(NullLogger<ProjectItemRepository>.Instance, db);
        var comparison = MappingComparison.Create(preparation.Collect().Single(), []);
        var review = new DeviceMappingReview([comparison], t => t.ToString(), k => k);
        review.BeginRework();
        var row = review.Rows.Single();
        row.Target = row.Options.Single(o => o.Type == DeviceType.Switch);
        Assert.AreEqual(1, review.PendingCount);
        Assert.AreEqual(DeviceType.Unknown, item.DeviceDetails.Type);
        Assert.AreEqual(DeviceType.Unknown, (await db.Devices.AsNoTracking().SingleAsync()).Type);
        row.Target = row.Options.Single(o => o.Type == DeviceType.Unknown);
        Assert.AreEqual(0, review.PendingCount);
        row.Target = row.Options.Single(o => o.Type == DeviceType.Switch);
        preparation.ApplySelected(repository, review);
        var saved = await db.Devices.AsNoTracking().SingleAsync();
        Assert.AreEqual(DeviceType.Switch, saved.Type);
        Assert.AreEqual(DeviceTypeSource.Manual, saved.TypeSource);
        Assert.IsNull(saved.TypeConfidence);
        Assert.AreEqual(saved.Type, item.DeviceDetails.Type);

        var reopened = new DeviceMappingReview([MappingComparison.Create(preparation.Collect().Single(), [])],
            t => t.ToString(), k => k);
        reopened.BeginRework();
        var existing = reopened.Rework!.Single();
        Assert.AreEqual(DeviceType.Switch, existing.Target.Type);
        Assert.AreEqual(0, reopened.PendingCount);
        existing.Target = existing.Options.Single(o => o.Type == DeviceType.Unknown);
        Assert.AreEqual(DeviceType.Switch, (await db.Devices.AsNoTracking().SingleAsync()).Type);
        preparation.ApplySelected(repository, reopened);
        Assert.AreEqual(DeviceType.Unknown, (await db.Devices.AsNoTracking().SingleAsync()).Type);
    }
}
