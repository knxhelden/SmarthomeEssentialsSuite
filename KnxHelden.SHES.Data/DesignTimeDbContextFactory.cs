using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace KnxHelden.SHES.Data;

// Never target a user's project database when scaffolding migrations.
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ShesDbContext>
{
    public ShesDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ShesDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options);
}
