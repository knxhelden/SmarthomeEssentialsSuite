using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KnxHelden.SHES.Data.Migrations;

[DbContext(typeof(ShesDbContext))]
[Migration("20261230112000_SuggestionContractV2")]
public sealed class SuggestionContractV2 : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Never reuse a pre-v2 request key, even after an interrupted delivery.
        UPDATE PendingSuggestions SET RequestId = lower(hex(randomblob(16))), Attempts = 0, RetryAt = 0;

        -- The payload is assembled at send time. An old response must not complete
        -- a renamed manufacturer's pending request. Never requeue delivered rows.
        CREATE TRIGGER RenamePendingManufacturer AFTER UPDATE OF Name ON Manufacturers
        WHEN OLD.Name IS NOT NEW.Name
        BEGIN
            UPDATE PendingSuggestions SET RequestId = lower(hex(randomblob(16))), Attempts = 0, RetryAt = 0
            WHERE ManufacturerId = NEW.Id;
        END;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TRIGGER RenamePendingManufacturer");
}
