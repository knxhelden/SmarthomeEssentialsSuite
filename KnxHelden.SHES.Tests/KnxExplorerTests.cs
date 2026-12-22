using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Services.Knx;
using KnxHelden.SHES.Data.Repositories.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    [TestMethod]
    public async Task ExplorerRebuildsAnalysisAndNavigatesPersistedLinks()
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-1_R-2" WriteFlag="Enabled" Links="GA-1"/>
            """);
        var source = new EtsProjectReader().Read(stream);
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        await db.Database.MigrateAsync();
        var repository = new ProjectRepository(NullLogger<ProjectRepository>.Instance, db);
        var project = KnxProjectMapper.Map(source);
        await repository.CreateAsync(project);
        var view = await KnxExplorer.LoadAsync(db, project.Id, key => key);
        var ga = view.Search(ExplorerSection.Groups, "light 1.001", "Address").Single();
        var obj = ga.Links.Single(l => l.Target.Section == ExplorerSection.Objects).Target;
        Assert.IsTrue(obj.Links.Any(l => l.Target == ga && l.Label == "Sending"));
        Assert.IsTrue(obj.Links.Any(l => l.Target.Kind == "Channel"));
        var device = obj.Links.Single(l => l.Target.Kind == "Device").Target;
        Assert.IsTrue(device.Links.Any(l => l.Target.Kind == "Line"));
        Assert.AreEqual("UnusedAddress", view.Search(ExplorerSection.Findings, "").Single().Kind);
        Assert.AreEqual("Switching", view.Search(ExplorerSection.Suggestions, "").Single().Kind);
        Assert.AreEqual(KnxAnalyzer.Analyze(source).Signals.Count, view.SignalCount);
        Assert.IsEmpty(db.ChangeTracker.Entries());
        Assert.IsEmpty((await KnxExplorer.LoadAsync(db, Guid.NewGuid(), key => key)).Items);
    }
}
