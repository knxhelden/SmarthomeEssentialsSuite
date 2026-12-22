using System;
using System.Linq;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KnxHelden.SHES.Tests;

public sealed partial class EtsProjectReaderTests
{
    private static async Task<KnxExplorer> LoadFunctions(ShesDbContext db)
    {
        using var stream = CommunicationArchive("""
            <ComObjectInstanceRef RefId="O-1_R-2" WriteFlag="Enabled" Links="GA-1 GA-2"/>
            """);
        var project = KnxProjectMapper.Map(new EtsProjectReader().Read(stream));
        await db.Database.MigrateAsync();
        await new ProjectRepository(NullLogger<ProjectRepository>.Instance, db).CreateAsync(project);
        return await KnxExplorer.LoadAsync(db, project.Id, k => k);
    }

    [TestMethod]
    public async Task FunctionDecisionsSurviveReanalysisAndProjectDeletion()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        var view = await LoadFunctions(db);
        var catalog = view.Functions;
        var f = view.Search(ExplorerSection.Suggestions, "").Single().Function!;
        Assert.AreEqual(FunctionStatus.Suggested, f.Status);
        Assert.AreEqual("Target", catalog.Check(f, true));
        f.Status = FunctionStatus.Confirmed;
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => catalog.SaveAsync(db, f));
        f.Bindings.First().IsTarget = true;
        f.Name = "Edited";
        var channel = catalog.Channels.Single();
        f.Ports.Add(new FunctionPort { ParticipantId = channel.Parent!.Value, ChannelId = channel.Id, Output = "A" });
        await catalog.SaveAsync(db, f);
        var manual = new BuildingFunction
        {
            ProjectId = f.ProjectId, InstallationId = f.InstallationId, Name = "Manual",
            Status = FunctionStatus.Draft, Kind = f.Kind
        };
        await catalog.SaveAsync(db, manual);
        var fresh = await KnxExplorer.LoadAsync(db, catalog.ProjectId, k => k);
        var stored = fresh.Search(ExplorerSection.Suggestions, "Edited").Single().Function!;
        Assert.AreEqual(FunctionStatus.Confirmed, stored.Status);
        Assert.AreEqual(2, stored.Bindings.Count);
        Assert.AreEqual(1, stored.Bindings.Count(b => b.IsTarget));
        Assert.AreEqual(channel.Id, stored.Ports.Single().ChannelId);
        stored.Status = FunctionStatus.Rejected;
        await fresh.Functions.SaveAsync(db, stored);
        var next = await KnxExplorer.LoadAsync(db, catalog.ProjectId, k => k);
        Assert.AreEqual(2, next.Search(ExplorerSection.Suggestions, "").Count());
        Assert.AreEqual(FunctionStatus.Rejected, next.Search(ExplorerSection.Suggestions, "Edited").Single().Function!.Status);
        await db.Projects.Where(p => p.Id == catalog.ProjectId).ExecuteDeleteAsync();
        Assert.AreEqual(0, await db.BuildingFunctions.CountAsync());
        Assert.AreEqual(0, await db.Set<KnxSignalBinding>().CountAsync());
        Assert.AreEqual(0, await db.Set<FunctionPort>().CountAsync());
    }

    [TestMethod]
    public async Task ApprovalChecksTypeReadPermissionObjectAndProjectScope()
    {
        await using var db = await DatabaseTests.OpenDatabaseAsync();
        var view = await LoadFunctions(db);
        var catalog = view.Functions;
        var f = view.Search(ExplorerSection.Suggestions, "").Single().Function!;
        var binding = f.Bindings.First();
        binding.IsTarget = true;
        Assert.IsNull(catalog.Check(f, true));
        binding.AllowRead = true;
        Assert.AreEqual("Read", catalog.Check(f, true));
        binding.AllowRead = false;
        binding.DptId = catalog.Types.First(t => t.Value.Main == 9).Key;
        Assert.AreEqual("Type", catalog.Check(f, true));
        binding.ComObjectId = Guid.NewGuid();
        Assert.AreEqual("Link", catalog.Check(f, true));
        f.Ports.Add(new FunctionPort { ParticipantId = Guid.NewGuid(), Output = "A" });
        Assert.AreEqual("Port", catalog.Check(f, true));
        f.LocationId = Guid.NewGuid();
        Assert.AreEqual("Location", catalog.Check(f, true));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => catalog.SaveAsync(db, f));
        Assert.AreEqual(FunctionStatus.Suggested, (await db.BuildingFunctions.SingleAsync()).Status);
    }
}
