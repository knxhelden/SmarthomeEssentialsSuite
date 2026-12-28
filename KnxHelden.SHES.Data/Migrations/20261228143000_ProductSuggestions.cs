using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KnxHelden.SHES.Data.Migrations;

// SQL-only outbox. Both the project repository (UPSERT) and catalog editor
// (EF updates/imports) participate in the transaction that changes the rule.
[DbContext(typeof(ShesDbContext))]
[Migration("20261228143000_ProductSuggestions")]
public sealed class ProductSuggestions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE ProductSharing (
            Enabled INTEGER PRIMARY KEY CHECK (Enabled = 1)
        );
        INSERT INTO ProductSharing (Enabled) VALUES (1);
        CREATE TABLE PendingSuggestions (
            ManufacturerId TEXT NOT NULL,
            OrderNumber TEXT NOT NULL,
            RequestId TEXT NOT NULL UNIQUE,
            Attempts INTEGER NOT NULL DEFAULT 0,
            RetryAt INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (ManufacturerId, OrderNumber)
        );

        CREATE TRIGGER QueueNewProduct AFTER INSERT ON PersonalProductRules
        WHEN NEW.Type > 0 AND EXISTS (SELECT 1 FROM ProductSharing)
        BEGIN
            INSERT INTO PendingSuggestions (ManufacturerId, OrderNumber, RequestId)
            VALUES (NEW.ManufacturerId, NEW.OrderNumber, lower(hex(randomblob(16))));
        END;

        CREATE TRIGGER QueueChangedProduct AFTER UPDATE OF Type ON PersonalProductRules
        WHEN OLD.Type IS NOT NEW.Type
        BEGIN
            DELETE FROM PendingSuggestions
            WHERE ManufacturerId = OLD.ManufacturerId AND OrderNumber = OLD.OrderNumber;
            INSERT INTO PendingSuggestions (ManufacturerId, OrderNumber, RequestId)
            SELECT NEW.ManufacturerId, NEW.OrderNumber, lower(hex(randomblob(16)))
            WHERE NEW.Type > 0 AND EXISTS (SELECT 1 FROM ProductSharing);
        END;

        CREATE TRIGGER ForgetDeletedProduct AFTER DELETE ON PersonalProductRules
        BEGIN
            DELETE FROM PendingSuggestions
            WHERE ManufacturerId = OLD.ManufacturerId AND OrderNumber = OLD.OrderNumber;
        END;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER ForgetDeletedProduct;
        DROP TRIGGER QueueChangedProduct;
        DROP TRIGGER QueueNewProduct;
        DROP TABLE PendingSuggestions;
        DROP TABLE ProductSharing;
        """);
}
