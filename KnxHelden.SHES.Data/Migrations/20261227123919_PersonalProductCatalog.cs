using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class PersonalProductCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PersonalProductRules",
                columns: table => new
                {
                    ManufacturerId = table.Column<string>(type: "TEXT", nullable: false),
                    OrderNumber = table.Column<string>(type: "TEXT", nullable: false),
                    Variant = table.Column<string>(type: "TEXT", nullable: false),
                    Type = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonalProductRules", x => new { x.ManufacturerId, x.OrderNumber, x.Variant });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PersonalProductRules");
        }
    }
}
