using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCabinetOrderNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrderNumber",
                table: "Cabinets",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OrderNumber",
                table: "Cabinets");
        }
    }
}
