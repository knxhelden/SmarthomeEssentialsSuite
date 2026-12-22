using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class FunctionDescription : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "BuildingFunctions",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                table: "BuildingFunctions");
        }
    }
}
