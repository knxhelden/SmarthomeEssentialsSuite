using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class EtsFunctions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EtsInactive",
                table: "KnxSignalBinding",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EtsName",
                table: "KnxSignalBinding",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FromEts",
                table: "KnxSignalBinding",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EtsInactive",
                table: "BuildingFunctions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "BuildingFunctions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FunctionTypeId",
                table: "BuildingFunctions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "KnxFunctionType",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxFunctionType", x => x.Id);
                    table.UniqueConstraint("AK_KnxFunctionType_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.ForeignKey(
                        name: "FK_KnxFunctionType_KnxInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "KnxInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingFunctions_InstallationId_ExternalId",
                table: "BuildingFunctions",
                columns: new[] { "InstallationId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BuildingFunctions_InstallationId_FunctionTypeId",
                table: "BuildingFunctions",
                columns: new[] { "InstallationId", "FunctionTypeId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxFunctionType_InstallationId_ExternalId",
                table: "KnxFunctionType",
                columns: new[] { "InstallationId", "ExternalId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_BuildingFunctions_KnxFunctionType_InstallationId_FunctionTypeId",
                table: "BuildingFunctions",
                columns: new[] { "InstallationId", "FunctionTypeId" },
                principalTable: "KnxFunctionType",
                principalColumns: new[] { "InstallationId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BuildingFunctions_KnxFunctionType_InstallationId_FunctionTypeId",
                table: "BuildingFunctions");

            migrationBuilder.DropTable(
                name: "KnxFunctionType");

            migrationBuilder.DropIndex(
                name: "IX_BuildingFunctions_InstallationId_ExternalId",
                table: "BuildingFunctions");

            migrationBuilder.DropIndex(
                name: "IX_BuildingFunctions_InstallationId_FunctionTypeId",
                table: "BuildingFunctions");

            migrationBuilder.DropColumn(
                name: "EtsInactive",
                table: "KnxSignalBinding");

            migrationBuilder.DropColumn(
                name: "EtsName",
                table: "KnxSignalBinding");

            migrationBuilder.DropColumn(
                name: "FromEts",
                table: "KnxSignalBinding");

            migrationBuilder.DropColumn(
                name: "EtsInactive",
                table: "BuildingFunctions");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "BuildingFunctions");

            migrationBuilder.DropColumn(
                name: "FunctionTypeId",
                table: "BuildingFunctions");
        }
    }
}
