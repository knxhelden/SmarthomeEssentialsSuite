using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class KnxBuildingFunctions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BuildingFunctions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LocationId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    SuggestionKey = table.Column<string>(type: "TEXT", nullable: true),
                    Status = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BuildingFunctions", x => x.Id);
                    table.UniqueConstraint("AK_BuildingFunctions_InstallationId_Id", x => new { x.InstallationId, x.Id });
                    table.ForeignKey(
                        name: "FK_BuildingFunctions_KnxInstallations_ProjectId_InstallationId",
                        columns: x => new { x.ProjectId, x.InstallationId },
                        principalTable: "KnxInstallations",
                        principalColumns: new[] { "ProjectId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BuildingFunctions_ProjectItems_ProjectId_LocationId",
                        columns: x => new { x.ProjectId, x.LocationId },
                        principalTable: "ProjectItems",
                        principalColumns: new[] { "ProjectId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "FunctionPort",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    FunctionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParticipantId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ChannelId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Output = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FunctionPort", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FunctionPort_BuildingFunctions_InstallationId_FunctionId",
                        columns: x => new { x.InstallationId, x.FunctionId },
                        principalTable: "BuildingFunctions",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FunctionPort_KnxChannels_ParticipantId_ChannelId",
                        columns: x => new { x.ParticipantId, x.ChannelId },
                        principalTable: "KnxChannels",
                        principalColumns: new[] { "ParticipantId", "Id" });
                    table.ForeignKey(
                        name: "FK_FunctionPort_KnxParticipants_InstallationId_ParticipantId",
                        columns: x => new { x.InstallationId, x.ParticipantId },
                        principalTable: "KnxParticipants",
                        principalColumns: new[] { "InstallationId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "KnxSignalBinding",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    FunctionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Role = table.Column<string>(type: "TEXT", nullable: false),
                    GroupAddressId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ComObjectId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DptId = table.Column<Guid>(type: "TEXT", nullable: true),
                    IsTarget = table.Column<bool>(type: "INTEGER", nullable: false),
                    AllowRead = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KnxSignalBinding", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KnxSignalBinding_BuildingFunctions_InstallationId_FunctionId",
                        columns: x => new { x.InstallationId, x.FunctionId },
                        principalTable: "BuildingFunctions",
                        principalColumns: new[] { "InstallationId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KnxSignalBinding_KnxAssociations_ComObjectId_GroupAddressId",
                        columns: x => new { x.ComObjectId, x.GroupAddressId },
                        principalTable: "KnxAssociations",
                        principalColumns: new[] { "ComObjectId", "GroupAddressId" });
                    table.ForeignKey(
                        name: "FK_KnxSignalBinding_KnxDpts_DptId",
                        column: x => x.DptId,
                        principalTable: "KnxDpts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_KnxSignalBinding_KnxGroupAddresses_InstallationId_GroupAddressId",
                        columns: x => new { x.InstallationId, x.GroupAddressId },
                        principalTable: "KnxGroupAddresses",
                        principalColumns: new[] { "InstallationId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingFunctions_InstallationId_SuggestionKey",
                table: "BuildingFunctions",
                columns: new[] { "InstallationId", "SuggestionKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BuildingFunctions_ProjectId_InstallationId",
                table: "BuildingFunctions",
                columns: new[] { "ProjectId", "InstallationId" });

            migrationBuilder.CreateIndex(
                name: "IX_BuildingFunctions_ProjectId_LocationId",
                table: "BuildingFunctions",
                columns: new[] { "ProjectId", "LocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_FunctionPort_FunctionId_ParticipantId_Output",
                table: "FunctionPort",
                columns: new[] { "FunctionId", "ParticipantId", "Output" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FunctionPort_InstallationId_FunctionId",
                table: "FunctionPort",
                columns: new[] { "InstallationId", "FunctionId" });

            migrationBuilder.CreateIndex(
                name: "IX_FunctionPort_InstallationId_ParticipantId",
                table: "FunctionPort",
                columns: new[] { "InstallationId", "ParticipantId" });

            migrationBuilder.CreateIndex(
                name: "IX_FunctionPort_ParticipantId_ChannelId",
                table: "FunctionPort",
                columns: new[] { "ParticipantId", "ChannelId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxSignalBinding_ComObjectId_GroupAddressId",
                table: "KnxSignalBinding",
                columns: new[] { "ComObjectId", "GroupAddressId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxSignalBinding_DptId",
                table: "KnxSignalBinding",
                column: "DptId");

            migrationBuilder.CreateIndex(
                name: "IX_KnxSignalBinding_FunctionId_Role",
                table: "KnxSignalBinding",
                columns: new[] { "FunctionId", "Role" },
                unique: true,
                filter: "IsTarget = 1");

            migrationBuilder.CreateIndex(
                name: "IX_KnxSignalBinding_FunctionId_Role_GroupAddressId",
                table: "KnxSignalBinding",
                columns: new[] { "FunctionId", "Role", "GroupAddressId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KnxSignalBinding_InstallationId_FunctionId",
                table: "KnxSignalBinding",
                columns: new[] { "InstallationId", "FunctionId" });

            migrationBuilder.CreateIndex(
                name: "IX_KnxSignalBinding_InstallationId_GroupAddressId",
                table: "KnxSignalBinding",
                columns: new[] { "InstallationId", "GroupAddressId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FunctionPort");

            migrationBuilder.DropTable(
                name: "KnxSignalBinding");

            migrationBuilder.DropTable(
                name: "BuildingFunctions");
        }
    }
}
