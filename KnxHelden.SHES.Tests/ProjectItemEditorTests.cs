using KnxHelden.SHES.App.ComponentModels;
using KnxHelden.SHES.Models.Observables;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Tests;

[TestClass]
public class ProjectItemEditorTests
{
    [TestMethod]
    public async Task InvalidNameAndFailureKeepDraftForRetry()
    {
        var item = new ObservableProjectItem { Name = "Alt" };
        int attempts = 0;
        var editor = new ProjectItemEditor(item, (_, _, _) =>
            ++attempts == 1 ? throw new InvalidOperationException() : Task.FromResult(true));

        editor.Name = " ";
        editor.Description = "Entwurf";
        await editor.CommitAsync();
        Assert.IsTrue(editor.InvalidName);
        Assert.AreEqual(0, attempts);

        editor.Name = "Neu";
        await editor.CommitAsync();
        Assert.IsTrue(editor.SaveFailed);
        Assert.AreEqual("Alt", item.Name);
        Assert.AreEqual("Neu", editor.Name);

        await editor.CommitAsync();
        Assert.IsFalse(editor.SaveFailed);
        Assert.AreEqual("Neu", item.Name);
        Assert.AreEqual("Entwurf", item.Description);
    }

    [TestMethod]
    public async Task RevertingDuringSaveWritesInOrderAndSkipsDuplicateCommits()
    {
        var item = new ObservableProjectItem { Name = "A" };
        var first = new TaskCompletionSource<bool>();
        int writes = 0;
        var editor = new ProjectItemEditor(item, (_, _, _) =>
            ++writes == 1 ? first.Task : Task.FromResult(true));
        await editor.CommitAsync();
        Assert.AreEqual(0, writes);
        editor.Name = "B";
        var pending = editor.CommitAsync();
        Assert.AreSame(pending, editor.CommitAsync());
        editor.Name = "A";
        var undo = editor.CommitAsync();
        Assert.AreEqual(1, writes);
        first.SetResult(true);
        await undo;
        Assert.AreEqual(2, writes);
        Assert.AreEqual("A", item.Name);
    }
}
