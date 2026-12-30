using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class ManufacturerAliases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Aliases",
                table: "Manufacturers",
                type: "TEXT",
                nullable: false,
                defaultValueSql: "'[]'");

            // Preserve legacy names only where the old reference unambiguously
            // identifies a single owner. Never merge manufacturers or change device IDs.
            migrationBuilder.Sql("""
                WITH candidates AS (
                    SELECT DISTINCT m.Id AS Owner, trim(p.ManufacturerName) AS Alias
                    FROM Manufacturers m JOIN KnxProducts p ON p.ManufacturerRefId = m.KnxRefId
                    WHERE trim(m.KnxRefId) <> '' AND trim(p.ManufacturerName) <> ''
                      AND trim(p.ManufacturerName) <> m.KnxRefId COLLATE NOCASE
                      AND upper(trim(p.ManufacturerName)) NOT GLOB 'M-[0-9A-F][0-9A-F][0-9A-F][0-9A-F]'
                ), approved AS (
                    SELECT min(Owner) AS Owner, min(Alias) AS Alias FROM candidates
                    WHERE NOT EXISTS (SELECT 1 FROM Manufacturers WHERE trim(Name) = Alias COLLATE NOCASE)
                    GROUP BY Alias COLLATE NOCASE HAVING count(DISTINCT Owner) = 1
                )
                UPDATE Manufacturers SET Aliases =
                    (SELECT json_group_array(Alias) FROM approved WHERE Owner = Manufacturers.Id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Aliases",
                table: "Manufacturers");
        }
    }
}
