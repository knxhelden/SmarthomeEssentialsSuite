using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class KnxDatapointCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "KnxDpts",
                columns: new[] { "Id", "BitLength", "Main", "Name", "Sub" },
                values: new object[,]
                {
                    { new Guid("9065741d-b0be-4b11-bb4d-000000010001"), 1, 1, "Schalten", 1 },
                    { new Guid("9065741d-b0be-4b11-bb4d-000000010007"), 1, 1, "Schritt", 7 },
                    { new Guid("9065741d-b0be-4b11-bb4d-000000010008"), 1, 1, "Auf/Ab", 8 },
                    { new Guid("9065741d-b0be-4b11-bb4d-000000030007"), 4, 3, "Relatives Dimmen", 7 },
                    { new Guid("9065741d-b0be-4b11-bb4d-000000050001"), 8, 5, "Prozentwert", 1 },
                    { new Guid("9065741d-b0be-4b11-bb4d-000000090001"), 16, 9, "Temperatur", 1 }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "KnxDpts",
                keyColumn: "Id",
                keyValue: new Guid("9065741d-b0be-4b11-bb4d-000000010001"));

            migrationBuilder.DeleteData(
                table: "KnxDpts",
                keyColumn: "Id",
                keyValue: new Guid("9065741d-b0be-4b11-bb4d-000000010007"));

            migrationBuilder.DeleteData(
                table: "KnxDpts",
                keyColumn: "Id",
                keyValue: new Guid("9065741d-b0be-4b11-bb4d-000000010008"));

            migrationBuilder.DeleteData(
                table: "KnxDpts",
                keyColumn: "Id",
                keyValue: new Guid("9065741d-b0be-4b11-bb4d-000000030007"));

            migrationBuilder.DeleteData(
                table: "KnxDpts",
                keyColumn: "Id",
                keyValue: new Guid("9065741d-b0be-4b11-bb4d-000000050001"));

            migrationBuilder.DeleteData(
                table: "KnxDpts",
                keyColumn: "Id",
                keyValue: new Guid("9065741d-b0be-4b11-bb4d-000000090001"));
        }
    }
}
