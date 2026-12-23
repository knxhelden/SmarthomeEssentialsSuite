using System;
using System.Threading.Tasks;
using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Observables;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

[TestClass]
public sealed class FunctionEditorTests
{
    private static readonly StructureFunction Original = new("A", null, Guid.NewGuid(),
        StandardFunctionType.Custom, Guid.NewGuid());

    [TestMethod]
    public async Task DuplicateEventsDoNotWriteAndOnlyLatestEditRefreshes()
    {
        var pending = new TaskCompletionSource();
        var writes = 0;
        var editor = new FunctionEditor(Original, _ => { writes++; return pending.Task; });
        Assert.IsFalse(await editor.CommitAsync(" ", "", Original.StandardType));
        Assert.IsFalse(await editor.CommitAsync("A", "", Original.StandardType));
        var first = editor.CommitAsync(" B ", "", Original.StandardType);
        Assert.IsFalse(await editor.CommitAsync("B", "", Original.StandardType));
        var last = editor.CommitAsync("B", "Details", StandardFunctionType.LightSwitching);
        pending.SetResult();
        Assert.IsFalse(await first);
        Assert.IsTrue(await last);
        Assert.AreEqual(2, writes);
        Assert.AreEqual(Original with { Name = "B", Description = "Details",
            StandardType = StandardFunctionType.LightSwitching }, editor.Value);
    }

    [TestMethod]
    public async Task FailedEditCanBeRetriedWithoutChangingText()
    {
        var attempts = 0;
        var editor = new FunctionEditor(Original, _ => ++attempts == 1
            ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask);
        Assert.IsFalse(await editor.CommitAsync("B", "", Original.StandardType));
        Assert.IsTrue(editor.SaveFailed);
        Assert.IsTrue(await editor.CommitAsync("B", "", Original.StandardType));
        Assert.IsFalse(editor.SaveFailed);
    }
}
