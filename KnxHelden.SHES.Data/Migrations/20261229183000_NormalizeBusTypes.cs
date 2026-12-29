using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KnxHelden.SHES.Data.Migrations;

[DbContext(typeof(ShesDbContext))]
[Migration("20261229183000_NormalizeBusTypes")]
public sealed class NormalizeBusTypes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Shelly and Squeezebox now share the IP category with Ethernet.
        migrationBuilder.Sql("UPDATE Devices SET BusType = 9 WHERE BusType IN (3, 4)");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // IP remains Ethernet. The original brands cannot be inferred.
        migrationBuilder.Sql("UPDATE Devices SET BusType = 0 WHERE BusType BETWEEN 10 AND 14");
    }
}
