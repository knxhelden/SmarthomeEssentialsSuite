using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class KnxTopologyAndProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KnxRefId",
                table: "Manufacturers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ApplicationProgramLoaded",
                table: "KnxParticipants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApplicationRefIds",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true,
                defaultValueSql: "'[]'");

            migrationBuilder.AddColumn<string>(
                name: "CompletionStatus",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HardwareProgramRefId",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IndividualAddressLoaded",
                table: "KnxParticipants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InstallationHints",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastDownload",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastModified",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ParametersLoaded",
                table: "KnxParticipants",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProductId",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Puid",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SegmentId",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SerialNumber",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UniqueId",
                table: "KnxParticipants",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "KnxLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "KnxLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DomainAddress",
                table: "KnxLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "KnxLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MediumRefId",
                table: "KnxLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Puid",
                table: "KnxLines",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultLineRefId",
                table: "KnxInstallations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Number",
                table: "KnxChannels",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Comment",
                table: "KnxAreas",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "KnxAreas",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "KnxAreas",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Puid",
                table: "KnxAreas",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "KnxAdditionalAddresses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Number = table.Column<int>(type: "INTEGER", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Comment = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxAdditionalAddresses", x => x.Id);
                    table.CheckConstraint("CK_AdditionalAddress", "Number BETWEEN 0 AND 255");
                    table.ForeignKey(
                        name: "FK_KnxAdditionalAddresses_KnxParticipants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalTable: "KnxParticipants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    Number = table.Column<int>(type: "INTEGER", nullable: true),
                    Version = table.Column<int>(type: "INTEGER", nullable: true),
                    MaskVersion = table.Column<string>(type: "TEXT", nullable: true),
                    ProgramType = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxApplications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KnxApplications_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxProducts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    OrderNumber = table.Column<string>(type: "TEXT", nullable: true),
                    ManufacturerRefId = table.Column<string>(type: "TEXT", nullable: true),
                    ManufacturerName = table.Column<string>(type: "TEXT", nullable: true),
                    HardwareRefId = table.Column<string>(type: "TEXT", nullable: true),
                    HardwareName = table.Column<string>(type: "TEXT", nullable: true),
                    HardwareSerialNumber = table.Column<string>(type: "TEXT", nullable: true),
                    HardwareVersion = table.Column<string>(type: "TEXT", nullable: true),
                    BusCurrent = table.Column<double>(type: "REAL", nullable: true),
                    IsRailMounted = table.Column<bool>(type: "INTEGER", nullable: true),
                    WidthInMillimeter = table.Column<double>(type: "REAL", nullable: true),
                    IsCoupler = table.Column<bool>(type: "INTEGER", nullable: true),
                    IsPowerSupply = table.Column<bool>(type: "INTEGER", nullable: true),
                    IsAccessory = table.Column<bool>(type: "INTEGER", nullable: true),
                    DefaultLanguage = table.Column<string>(type: "TEXT", nullable: true),
                    TranslationsJson = table.Column<string>(type: "TEXT", nullable: true),
                    CatalogItemsJson = table.Column<string>(type: "TEXT", nullable: true),
                    HardwareProgramsJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxProducts", x => x.Id);
                    table.UniqueConstraint("AK_KnxProducts_ProjectId_Id", x => new { x.ProjectId, x.Id });
                    table.ForeignKey(
                        name: "FK_KnxProducts_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxSegments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    LineId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    Puid = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    Comment = table.Column<string>(type: "TEXT", nullable: true),
                    MediumRefId = table.Column<string>(type: "TEXT", nullable: true),
                    Medium = table.Column<string>(type: "TEXT", nullable: true),
                    DomainAddress = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxSegments", x => x.Id);
                    table.UniqueConstraint("AK_KnxSegments_LineId_Id", x => new { x.LineId, x.Id });
                    table.CheckConstraint("CK_SegmentNumber", "Number BETWEEN 0 AND 127");
                    table.ForeignKey(
                        name: "FK_KnxSegments_KnxLines_LineId",
                        column: x => x.LineId,
                        principalTable: "KnxLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "Manufacturers",
                keyColumn: "Id",
                keyValue: new Guid("0cf31014-48d7-4d3e-8596-ba88e7a90213"),
                column: "KnxRefId",
                value: null);

            migrationBuilder.UpdateData(
                table: "Manufacturers",
                keyColumn: "Id",
                keyValue: new Guid("9a644771-78cf-4088-aa18-29575d0d643c"),
                column: "KnxRefId",
                value: null);

            migrationBuilder.CreateIndex(
                name: "IX_Manufacturers_KnxRefId",
                table: "Manufacturers",
                column: "KnxRefId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_LineId_SegmentId",
                table: "KnxParticipants",
                columns: new[] { "LineId", "SegmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_ProjectId_ProductId",
                table: "KnxParticipants",
                columns: new[] { "ProjectId", "ProductId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ParticipantSegment",
                table: "KnxParticipants",
                sql: "SegmentId IS NULL OR LineId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_KnxAdditionalAddresses_ParticipantId",
                table: "KnxAdditionalAddresses",
                column: "ParticipantId");

            migrationBuilder.CreateIndex(
                name: "IX_KnxApplications_ProjectId_ExternalId",
                table: "KnxApplications",
                columns: new[] { "ProjectId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxProducts_ProjectId_ExternalId",
                table: "KnxProducts",
                columns: new[] { "ProjectId", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxSegments_LineId_Number",
                table: "KnxSegments",
                columns: new[] { "LineId", "Number" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_KnxParticipants_KnxProducts_ProjectId_ProductId",
                table: "KnxParticipants",
                columns: new[] { "ProjectId", "ProductId" },
                principalTable: "KnxProducts",
                principalColumns: new[] { "ProjectId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_KnxParticipants_KnxSegments_LineId_SegmentId",
                table: "KnxParticipants",
                columns: new[] { "LineId", "SegmentId" },
                principalTable: "KnxSegments",
                principalColumns: new[] { "LineId", "Id" });

            migrationBuilder.Sql("UPDATE KnxParticipants SET ApplicationRefIds = json_array(ApplicationRefId) WHERE ApplicationRefId IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_KnxParticipants_KnxProducts_ProjectId_ProductId",
                table: "KnxParticipants");

            migrationBuilder.DropForeignKey(
                name: "FK_KnxParticipants_KnxSegments_LineId_SegmentId",
                table: "KnxParticipants");

            migrationBuilder.DropTable(
                name: "KnxAdditionalAddresses");

            migrationBuilder.DropTable(
                name: "KnxApplications");

            migrationBuilder.DropTable(
                name: "KnxProducts");

            migrationBuilder.DropTable(
                name: "KnxSegments");

            migrationBuilder.DropIndex(
                name: "IX_Manufacturers_KnxRefId",
                table: "Manufacturers");

            migrationBuilder.DropIndex(
                name: "IX_KnxParticipants_LineId_SegmentId",
                table: "KnxParticipants");

            migrationBuilder.DropIndex(
                name: "IX_KnxParticipants_ProjectId_ProductId",
                table: "KnxParticipants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ParticipantSegment",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "KnxRefId",
                table: "Manufacturers");

            migrationBuilder.DropColumn(
                name: "ApplicationProgramLoaded",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "ApplicationRefIds",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "CompletionStatus",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "HardwareProgramRefId",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "IndividualAddressLoaded",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "InstallationHints",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "LastDownload",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "LastModified",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "ParametersLoaded",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "ProductId",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "Puid",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "SegmentId",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "SerialNumber",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "UniqueId",
                table: "KnxParticipants");

            migrationBuilder.DropColumn(
                name: "Comment",
                table: "KnxLines");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "KnxLines");

            migrationBuilder.DropColumn(
                name: "DomainAddress",
                table: "KnxLines");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "KnxLines");

            migrationBuilder.DropColumn(
                name: "MediumRefId",
                table: "KnxLines");

            migrationBuilder.DropColumn(
                name: "Puid",
                table: "KnxLines");

            migrationBuilder.DropColumn(
                name: "DefaultLineRefId",
                table: "KnxInstallations");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "KnxChannels");

            migrationBuilder.DropColumn(
                name: "Comment",
                table: "KnxAreas");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "KnxAreas");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "KnxAreas");

            migrationBuilder.DropColumn(
                name: "Puid",
                table: "KnxAreas");
        }
    }
}
