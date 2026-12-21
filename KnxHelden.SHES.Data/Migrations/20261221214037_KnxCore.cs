using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class KnxCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS temp.ShesOwners;
                DROP TABLE IF EXISTS temp.ShesCheck;
                -- Walk only from real buildings. Cycles, missing parents and unknown projects
                -- cannot acquire an owner. Never guess based on project count or names.
                CREATE TEMP TABLE ShesOwners (Id TEXT PRIMARY KEY, ProjectId TEXT NOT NULL);
                WITH RECURSIVE tree(Id, ProjectId) AS (
                    SELECT b.Id, b.ProjectId FROM Buildings b
                    JOIN Projects p ON p.Id = b.ProjectId
                    JOIN ProjectItems i ON i.Id = b.Id WHERE i.ParentId IS NULL
                    UNION ALL
                    SELECT i.Id, t.ProjectId FROM ProjectItems i JOIN tree t ON t.Id = i.ParentId
                )
                INSERT INTO ShesOwners SELECT * FROM tree;

                CREATE TEMP TABLE ShesCheck (
                    Valid INTEGER CONSTRAINT "SHES: Projektbaum mit verwaisten Elementen, Zyklus oder widerspruechlicher Projektzuordnung" CHECK (Valid = 1)
                );
                INSERT INTO ShesCheck SELECT
                    (SELECT COUNT(*) FROM ShesOwners) = (SELECT COUNT(*) FROM ProjectItems)
                    AND NOT EXISTS (SELECT 1 FROM Buildings b JOIN ShesOwners t ON t.Id=b.Id
                                    WHERE b.ProjectId IS NOT NULL AND b.ProjectId <> t.ProjectId)
                    AND NOT EXISTS (SELECT 1 FROM pragma_foreign_key_check);

                """);

            // Finish validation before disabling SQLite foreign keys for the table rebuild.
            migrationBuilder.Sql("PRAGMA foreign_keys = OFF;", suppressTransaction: true);
            migrationBuilder.Sql("""
                CREATE TABLE NewProjectItems (
                    Id TEXT PRIMARY KEY NOT NULL, ProjectId TEXT NOT NULL, Name TEXT NOT NULL,
                    Description TEXT, Comment TEXT, ParentId TEXT,
                    UNIQUE (ProjectId, Id),
                    FOREIGN KEY (ProjectId) REFERENCES Projects(Id) ON DELETE CASCADE,
                    FOREIGN KEY (ProjectId, ParentId) REFERENCES NewProjectItems(ProjectId, Id)
                );
                INSERT INTO NewProjectItems
                SELECT i.Id, t.ProjectId, i.Name, i.Description, i.Comment, i.ParentId
                FROM ProjectItems i JOIN ShesOwners t ON t.Id=i.Id;

                CREATE TABLE NewBuildings (Id TEXT PRIMARY KEY NOT NULL REFERENCES ProjectItems(Id) ON DELETE CASCADE);
                INSERT INTO NewBuildings SELECT Id FROM Buildings;
                DROP TABLE Buildings;
                DROP TABLE ProjectItems;
                ALTER TABLE NewProjectItems RENAME TO ProjectItems;
                ALTER TABLE NewBuildings RENAME TO Buildings;
                DROP TABLE ShesOwners;
                """);
            migrationBuilder.CreateTable(
                name: "KnxDpts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Main = table.Column<int>(type: "INTEGER", nullable: false),
                    Sub = table.Column<int>(type: "INTEGER", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    BitLength = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxDpts", x => x.Id);
                    table.CheckConstraint("CK_Dpt", "Main BETWEEN 1 AND 65535 AND Sub BETWEEN 0 AND 65535 AND BitLength > 0");
                });

            migrationBuilder.CreateTable(
                name: "KnxInstallations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    AddressStyle = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxInstallations", x => x.Id);
                    table.UniqueConstraint("AK_KnxInstallations_ProjectId_Id", x => new { x.ProjectId, x.Id });
                    table.CheckConstraint("CK_AddressStyle", "AddressStyle BETWEEN 0 AND 2");
                    table.ForeignKey(
                        name: "FK_KnxInstallations_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxAreas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxAreas", x => x.Id);
                    table.UniqueConstraint("AK_KnxAreas_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.CheckConstraint("CK_AreaNumber", "Number BETWEEN 0 AND 15");
                    table.ForeignKey(
                        name: "FK_KnxAreas_KnxInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "KnxInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxGroupRanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    Start = table.Column<int>(type: "INTEGER", nullable: true),
                    End = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxGroupRanges", x => x.Id);
                    table.UniqueConstraint("AK_KnxGroupRanges_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.CheckConstraint("CK_Range", "ParentId <> Id AND Start BETWEEN 0 AND 65535 AND End BETWEEN 0 AND 65535 AND Start <= End");
                    table.ForeignKey(
                        name: "FK_KnxGroupRanges_KnxGroupRanges_InstallationId_ParentId",
                        columns: x => new { x.InstallationId, x.ParentId },
                        principalTable: "KnxGroupRanges",
                        principalColumns: new[] { "InstallationId", "Id" });
                    table.ForeignKey(
                        name: "FK_KnxGroupRanges_KnxInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "KnxInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AreaId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    Medium = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxLines", x => x.Id);
                    table.UniqueConstraint("AK_KnxLines_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.CheckConstraint("CK_LineNumber", "Number BETWEEN 0 AND 15");
                    table.ForeignKey(
                        name: "FK_KnxLines_KnxAreas_InstallationId_AreaId",
                        columns: x => new { x.InstallationId, x.AreaId },
                        principalTable: "KnxAreas",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxGroupAddresses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RangeId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Address = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxGroupAddresses", x => x.Id);
                    table.UniqueConstraint("AK_KnxGroupAddresses_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.CheckConstraint("CK_GroupAddress", "Address BETWEEN 1 AND 65535");
                    table.ForeignKey(
                        name: "FK_KnxGroupAddresses_KnxGroupRanges_InstallationId_RangeId",
                        columns: x => new { x.InstallationId, x.RangeId },
                        principalTable: "KnxGroupRanges",
                        principalColumns: new[] { "InstallationId", "Id" });
                    table.ForeignKey(
                        name: "FK_KnxGroupAddresses_KnxInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "KnxInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxParticipants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LineId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Number = table.Column<int>(type: "INTEGER", nullable: true),
                    AddressIssue = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    ProductRefId = table.Column<string>(type: "TEXT", nullable: true),
                    ApplicationRefId = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxParticipants", x => x.Id);
                    table.UniqueConstraint("AK_KnxParticipants_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.CheckConstraint("CK_ParticipantNumber", "Number IS NULL OR (LineId IS NOT NULL AND Number BETWEEN 0 AND 255 AND AddressIssue = 0)");
                    table.ForeignKey(
                        name: "FK_KnxParticipants_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KnxParticipants_KnxInstallations_ProjectId_InstallationId",
                        columns: x => new { x.ProjectId, x.InstallationId },
                        principalTable: "KnxInstallations",
                        principalColumns: new[] { "ProjectId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KnxParticipants_KnxLines_InstallationId_LineId",
                        columns: x => new { x.InstallationId, x.LineId },
                        principalTable: "KnxLines",
                        principalColumns: new[] { "InstallationId", "Id" });
                    table.ForeignKey(
                        name: "FK_KnxParticipants_ProjectItems_ProjectId_DeviceId",
                        columns: x => new { x.ProjectId, x.DeviceId },
                        principalTable: "ProjectItems",
                        principalColumns: new[] { "ProjectId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "KnxAddressDpts",
                columns: table => new
                {
                    DatapointTypesId = table.Column<Guid>(type: "TEXT", nullable: false),
                    KnxGroupAddressId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxAddressDpts", x => new { x.DatapointTypesId, x.KnxGroupAddressId });
                    table.ForeignKey(
                        name: "FK_KnxAddressDpts_KnxDpts_DatapointTypesId",
                        column: x => x.DatapointTypesId,
                        principalTable: "KnxDpts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KnxAddressDpts_KnxGroupAddresses_KnxGroupAddressId",
                        column: x => x.KnxGroupAddressId,
                        principalTable: "KnxGroupAddresses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxChannels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxChannels", x => x.Id);
                    table.UniqueConstraint("AK_KnxChannels_ParticipantId_Id", x => new { x.ParticipantId, x.Id });
                    table.ForeignKey(
                        name: "FK_KnxChannels_KnxParticipants_InstallationId_ParticipantId",
                        columns: x => new { x.InstallationId, x.ParticipantId },
                        principalTable: "KnxParticipants",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxComObjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ChannelId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: true),
                    Number = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: true),
                    FunctionText = table.Column<string>(type: "TEXT", nullable: true),
                    BitLength = table.Column<int>(type: "INTEGER", nullable: true),
                    Communication = table.Column<bool>(type: "INTEGER", nullable: true),
                    Read = table.Column<bool>(type: "INTEGER", nullable: true),
                    Write = table.Column<bool>(type: "INTEGER", nullable: true),
                    Transmit = table.Column<bool>(type: "INTEGER", nullable: true),
                    Update = table.Column<bool>(type: "INTEGER", nullable: true),
                    ReadOnInit = table.Column<bool>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxComObjects", x => x.Id);
                    table.UniqueConstraint("AK_KnxComObjects_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.CheckConstraint("CK_Object", "Number >= 0 AND BitLength > 0");
                    table.ForeignKey(
                        name: "FK_KnxComObjects_KnxChannels_ParticipantId_ChannelId",
                        columns: x => new { x.ParticipantId, x.ChannelId },
                        principalTable: "KnxChannels",
                        principalColumns: new[] { "ParticipantId", "Id" });
                    table.ForeignKey(
                        name: "FK_KnxComObjects_KnxParticipants_InstallationId_ParticipantId",
                        columns: x => new { x.InstallationId, x.ParticipantId },
                        principalTable: "KnxParticipants",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxAssociations",
                columns: table => new
                {
                    ComObjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GroupAddressId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    IsSending = table.Column<bool>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxAssociations", x => new { x.ComObjectId, x.GroupAddressId });
                    table.ForeignKey(
                        name: "FK_KnxAssociations_KnxComObjects_InstallationId_ComObjectId",
                        columns: x => new { x.InstallationId, x.ComObjectId },
                        principalTable: "KnxComObjects",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KnxAssociations_KnxGroupAddresses_InstallationId_GroupAddressId",
                        columns: x => new { x.InstallationId, x.GroupAddressId },
                        principalTable: "KnxGroupAddresses",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KnxObjectDpts",
                columns: table => new
                {
                    DatapointTypesId = table.Column<Guid>(type: "TEXT", nullable: false),
                    KnxComObjectId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxObjectDpts", x => new { x.DatapointTypesId, x.KnxComObjectId });
                    table.ForeignKey(
                        name: "FK_KnxObjectDpts_KnxComObjects_KnxComObjectId",
                        column: x => x.KnxComObjectId,
                        principalTable: "KnxComObjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KnxObjectDpts_KnxDpts_DatapointTypesId",
                        column: x => x.DatapointTypesId,
                        principalTable: "KnxDpts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectItems_ProjectId_ParentId",
                table: "ProjectItems",
                columns: new[] { "ProjectId", "ParentId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxAddressDpts_KnxGroupAddressId",
                table: "KnxAddressDpts",
                column: "KnxGroupAddressId");

            migrationBuilder.CreateIndex(
                name: "IX_KnxAreas_InstallationId_Number",
                table: "KnxAreas",
                columns: new[] { "InstallationId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxAssociations_ComObjectId",
                table: "KnxAssociations",
                column: "ComObjectId",
                unique: true,
                filter: "IsSending = 1");

            migrationBuilder.CreateIndex(
                name: "IX_KnxAssociations_InstallationId_ComObjectId",
                table: "KnxAssociations",
                columns: new[] { "InstallationId", "ComObjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxAssociations_InstallationId_GroupAddressId",
                table: "KnxAssociations",
                columns: new[] { "InstallationId", "GroupAddressId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxChannels_InstallationId_ParticipantId",
                table: "KnxChannels",
                columns: new[] { "InstallationId", "ParticipantId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxComObjects_InstallationId_ParticipantId",
                table: "KnxComObjects",
                columns: new[] { "InstallationId", "ParticipantId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxComObjects_ParticipantId_ChannelId",
                table: "KnxComObjects",
                columns: new[] { "ParticipantId", "ChannelId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxComObjects_ParticipantId_Number",
                table: "KnxComObjects",
                columns: new[] { "ParticipantId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxDpts_Main",
                table: "KnxDpts",
                column: "Main",
                unique: true,
                filter: "Sub IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_KnxDpts_Main_Sub",
                table: "KnxDpts",
                columns: new[] { "Main", "Sub" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxGroupAddresses_InstallationId_Address",
                table: "KnxGroupAddresses",
                columns: new[] { "InstallationId", "Address" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxGroupAddresses_InstallationId_RangeId",
                table: "KnxGroupAddresses",
                columns: new[] { "InstallationId", "RangeId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxGroupRanges_InstallationId_ParentId",
                table: "KnxGroupRanges",
                columns: new[] { "InstallationId", "ParentId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxLines_AreaId_Number",
                table: "KnxLines",
                columns: new[] { "AreaId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxLines_InstallationId_AreaId",
                table: "KnxLines",
                columns: new[] { "InstallationId", "AreaId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxObjectDpts_KnxComObjectId",
                table: "KnxObjectDpts",
                column: "KnxComObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_DeviceId",
                table: "KnxParticipants",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_InstallationId_LineId",
                table: "KnxParticipants",
                columns: new[] { "InstallationId", "LineId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_LineId_Number",
                table: "KnxParticipants",
                columns: new[] { "LineId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_ProjectId_DeviceId",
                table: "KnxParticipants",
                columns: new[] { "ProjectId", "DeviceId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxParticipants_ProjectId_InstallationId",
                table: "KnxParticipants",
                columns: new[] { "ProjectId", "InstallationId" });

            // Guard against reparenting a node beneath one of its descendants.
            foreach (var table in new[] { "ProjectItems", "KnxGroupRanges" })
            {
                foreach (var action in new[] { "INSERT", "UPDATE" })
                {
                    migrationBuilder.Sql($"""
                        CREATE TRIGGER PreventCycle_{table}_{action}
                        BEFORE {action} ON {table} WHEN NEW.ParentId IS NOT NULL
                        BEGIN
                            SELECT RAISE(ABORT, 'SHES: Zyklus in {table}')
                            WHERE EXISTS (
                                WITH RECURSIVE ancestors(Id) AS (
                                    SELECT NEW.ParentId
                                    UNION
                                    SELECT t.ParentId FROM {table} t JOIN ancestors a ON t.Id=a.Id
                                )
                                SELECT 1 FROM ancestors WHERE Id=NEW.Id
                            );
                        END;
                        """);
                }
            }
            const string guid = "hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || " +
                "substr(hex(randomblob(2)),2) || '-8' || substr(hex(randomblob(2)),2) || '-' || hex(randomblob(6))";
            migrationBuilder.Sql($"""
                -- BusType.Knx = 1. Preserve all original columns, including unresolved values.
                CREATE TEMP TABLE ShesLegacy AS
                SELECT d.Id, i.ProjectId, d.KnxTopologyArea AS Area, d.KnxTopologyLine AS Line,
                       d.KnxTopologyAddress AS Number,
                       count(*) OVER (PARTITION BY i.ProjectId, d.KnxTopologyArea, d.KnxTopologyLine, d.KnxTopologyAddress) AS Copies
                FROM Devices d JOIN ProjectItems i ON d.Id=i.Id WHERE d.BusType=1;

                INSERT INTO KnxInstallations (Id, ProjectId, Name, AddressStyle)
                SELECT {guid}, Id, 'KNX', 0 FROM Projects;

                INSERT INTO KnxAreas (Id, InstallationId, Number)
                SELECT {guid}, k.Id, d.Area FROM ShesLegacy d
                JOIN KnxInstallations k ON k.ProjectId=d.ProjectId
                WHERE d.Area BETWEEN 0 AND 15 GROUP BY k.Id, d.Area;

                INSERT INTO KnxLines (Id, InstallationId, AreaId, Number)
                SELECT {guid}, k.Id, a.Id, d.Line FROM ShesLegacy d
                JOIN KnxInstallations k ON k.ProjectId=d.ProjectId
                JOIN KnxAreas a ON a.InstallationId=k.Id AND a.Number=d.Area
                WHERE d.Line BETWEEN 0 AND 15 GROUP BY k.Id, a.Id, d.Line;

                -- Do not award a duplicate address to whichever row happens to come first.
                -- AddressIssue: 0 none, 1 incomplete, 2 invalid, 3 duplicate.
                INSERT INTO KnxParticipants (Id, ProjectId, InstallationId, DeviceId, LineId, Number, AddressIssue)
                SELECT {guid}, d.ProjectId, k.Id, d.Id, l.Id,
                       CASE WHEN l.Id IS NOT NULL AND d.Number BETWEEN 0 AND 255 AND Copies=1 THEN d.Number END,
                       CASE WHEN d.Area NOT BETWEEN 0 AND 15 OR d.Line NOT BETWEEN 0 AND 15 OR d.Number NOT BETWEEN 0 AND 255 THEN 2
                            WHEN l.Id IS NULL OR d.Number IS NULL THEN 1
                            WHEN Copies>1 THEN 3 ELSE 0 END
                FROM ShesLegacy d
                JOIN KnxInstallations k ON k.ProjectId=d.ProjectId
                LEFT JOIN KnxAreas a ON a.InstallationId=k.Id AND a.Number=d.Area
                LEFT JOIN KnxLines l ON l.AreaId=a.Id AND l.Number=d.Line;

                INSERT INTO ShesCheck SELECT NOT EXISTS (SELECT 1 FROM pragma_foreign_key_check)
                    AND (SELECT COUNT(*) FROM KnxParticipants) = (SELECT COUNT(*) FROM ShesLegacy);
                DROP TABLE ShesLegacy;
                DROP TABLE ShesCheck;
                """);
            migrationBuilder.Sql("PRAGMA foreign_keys = ON;", suppressTransaction: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("KNX-Verknüpfungen können im alten Schema nicht gespeichert werden. Sicherung wiederherstellen.");
    }
}
