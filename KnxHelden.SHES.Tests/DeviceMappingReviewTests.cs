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
        return new(device, proposal, []);
    }

    private static DeviceMappingReview Review(params MappingComparison[] examples) =>
        new(examples, t => t == DeviceType.DimmingActuator ? "Dimmaktor" : t.ToString(), key => key);

    [TestMethod]
    public void ReworkKeepsUncheckedMatchesAndUnresolvedDevicesOnly()
    {
        var review = Review(Example(), Example(), Example(confidence: DeviceTypeConfidence.Low),
            Example(status: DeviceTypeStatus.NoMatch), Example(status: DeviceTypeStatus.Ambiguous), Example(manual: true));
        Assert.HasCount(2, review.ClearMatches);
        review.ClearMatches[1].Selected = false;
        review.BeginRework();
        CollectionAssert.AreEquivalent(review.Rows.Skip(1).ToArray(), review.Visible(null, ""));
        review.Rows[1].Selected = true;
        Assert.HasCount(5, review.Visible(null, ""));
        Assert.AreEqual(2, review.SelectedCount);
    }

    [TestMethod]
    public void SelectAllOnlyAffectsClearMatches()
    {
        var review = Review(Example(), Example(), Example(status: DeviceTypeStatus.NoMatch), Example(manual: true));
        review.SelectAllClear(false);
        Assert.AreEqual(0, review.PendingCount);
        review.SelectAllClear(true);
        Assert.AreEqual(2, review.PendingCount);
        review.BeginRework();
        Assert.HasCount(2, review.Rework!);
    }

    [TestMethod]
    public void OnlyNewClearMatchesAreSelectedAndExistingChoicesRequireRelease()
    {
        var review = Review(Example(), Example(confidence: DeviceTypeConfidence.Low),
            Example(status: DeviceTypeStatus.NoMatch), Example(status: DeviceTypeStatus.Ambiguous),
            Example(manual: true), Example(current: DeviceType.Switch),
            Example(current: DeviceType.DimmingActuator, reviewed: true));
        Assert.AreEqual(1, review.SelectedCount);
        Assert.IsTrue(review.Rows[0].Selected);
        foreach (var row in review.Rows.Where(r => r.IsProtected))
        {
            row.Selected = true;
            row.Target = row.Options.Single(o => o.Type == DeviceType.Switch);
            Assert.IsFalse(row.Selected);
            Assert.AreEqual(ReviewStatus.Protected, row.Status);
            Assert.IsFalse(row.HasChange);
            row.Unlock();
            Assert.IsFalse(row.Selected);
            row.Target = row.Options.Single(o => o.Type == DeviceType.BinaryInput);
            Assert.AreEqual(ReviewStatus.Manual, row.Status);
            Assert.IsFalse(row.Selected);
        }
        Assert.AreEqual(1, review.SelectedCount);
        Assert.AreEqual(DeviceType.Unknown, review.Rows[4].Device.CurrentType);
    }

    [TestMethod]
    public void ExplicitUnknownAndCorrectionsRemainManualAcrossSearchAndSort()
    {
        var review = Review(Example(), Example("1.1.2", DeviceTypeStatus.NoMatch));
        var unknown = review.Rows[1];
        unknown.Selected = true;
        Assert.IsFalse(unknown.Selected);
        unknown.Target = unknown.Options.Single(o => o.Type == DeviceType.Unknown);
        Assert.AreEqual(DeviceType.Unknown, unknown.Target!.Type);
        Assert.IsFalse(unknown.HasChange);
        var row = review.Rows[0];
        row.Selected = false;
        row.Target = row.Options.Single(o => o.Type == DeviceType.SmokeAlarm);
        Assert.AreEqual(0, review.SelectedCount);
        Assert.AreEqual("Dimmaktor", row.Proposal);
        review.Sort(ReviewColumn.Address);
        Assert.AreSame(unknown, review.Visible(null, "")[0]);
        review.Sort(ReviewColumn.Address);
        Assert.AreSame(row, review.Visible(null, "")[0]);
        Assert.IsEmpty(review.Visible(ReviewStatus.Clear, ""));
        Assert.AreSame(row, review.Visible(ReviewStatus.Manual, " smokealarm ").Single());
        Assert.IsEmpty(review.Visible(null, "missing"));
        Assert.AreEqual(0, review.SelectedCount);
        Assert.AreEqual(DeviceType.SmokeAlarm, review.Visible(null, "dimmAKTOR").Single().Target!.Type);
    }

    [TestMethod]
    public void AllColumnsUseSearchableDisplayValuesAndSupportBothSortDirections()
    {
        var review = Review(Example(), Example("1.1.2", DeviceTypeStatus.Ambiguous));
        foreach (var column in Enum.GetValues<ReviewColumn>())
        {
            var value = review.Rows[0].Cell(column);
            Assert.IsFalse(string.IsNullOrEmpty(value));
            CollectionAssert.Contains(review.Visible(null, value), review.Rows[0]);
            review.Sort(column);
            Assert.IsFalse(review.Descending);
            Assert.HasCount(2, review.Visible(null, ""));
            review.Sort(column);
            Assert.IsTrue(review.Descending);
            Assert.HasCount(2, review.Visible(null, ""));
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
        var review = new DeviceMappingReview([new MappingComparison(device, proposal, [])],
            t => t.ToString(), k => k);
        review.BeginRework();
        Assert.HasCount(0, review.Visible(null, ""));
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
    }
}
