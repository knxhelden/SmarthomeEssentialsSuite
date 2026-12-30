using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KnxHelden.SHES.Data;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Services.Knx;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Tests;

// Write an actual pre-mapping database without reintroducing legacy fields into the runtime model.
internal sealed class LegacyImportContext(ShesDbContext db, EtsFile file, List<EtsImportMapping> mappings)
    : ShesDbContext(new DbContextOptionsBuilder<ShesDbContext>().UseSqlite(db.Database.GetDbConnection()).Options)
{
    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<KnxInstallation>().Ignore(i => i.DefaultLineId);
        model.Entity<KnxFunctionType>().Ignore(t => t.StandardType);
        model.Entity<KnxParticipant>().Ignore(p => p.ProgramKey).Ignore(p => p.ApplicationIds);
        model.Entity<KnxImportRun>().Property<string>("SourceId");
        model.Entity<ProjectItem>().Property<string>("EtsSpaceKey");
        foreach (var type in new[] { typeof(KnxInstallation), typeof(KnxArea), typeof(KnxLine), typeof(KnxSegment),
            typeof(KnxProductInfo), typeof(KnxApplication), typeof(KnxParticipant), typeof(KnxChannel),
            typeof(KnxComObject), typeof(KnxGroupAddress), typeof(KnxGroupRange), typeof(KnxFunctionType), typeof(BuildingFunction) })
            model.Entity(type).Property<string>("ExternalId");
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<EntityBase>())
        {
            if (entry.Entity is KnxImportRun) entry.Property("SourceId").CurrentValue = file.Project.Id;
            var m = mappings.FirstOrDefault(x => x.EntityId == entry.Entity.Id && x.EntityType != "Project");
            if (m != null) entry.Property(m.KeyKind).CurrentValue = m.ExternalId;
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}
