using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class LocalProductOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
        CREATE TABLE LegacyProductRules AS SELECT * FROM PersonalProductRules;
        CREATE TABLE LegacySuggestions AS SELECT * FROM PendingSuggestions;
        DELETE FROM PendingSuggestions;
        DROP TABLE PersonalProductRules;
        CREATE TABLE PersonalProductRules (
            ManufacturerId TEXT NOT NULL REFERENCES Manufacturers(Id) ON DELETE RESTRICT,
            OrderNumber TEXT NOT NULL,
            Type INTEGER NULL,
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
        }

        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("Manufacturer references cannot be reconstructed.");
    }
}
