using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowRepeatedKnxObjectNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_KnxComObjects_ParticipantId_Number",
                table: "KnxComObjects");

            migrationBuilder.CreateIndex(
                name: "IX_KnxComObjects_ParticipantId_Number",
                table: "KnxComObjects",
                columns: new[] { "ParticipantId", "Number" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_KnxComObjects_ParticipantId_Number",
                table: "KnxComObjects");

            migrationBuilder.CreateIndex(
                name: "IX_KnxComObjects_ParticipantId_Number",
                table: "KnxComObjects",
                columns: new[] { "ParticipantId", "Number" },
                unique: true);
        }
    }
}
