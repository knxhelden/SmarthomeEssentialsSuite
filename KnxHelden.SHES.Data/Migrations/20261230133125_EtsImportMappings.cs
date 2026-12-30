using System;
using System.Linq;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KnxHelden.SHES.Data.Migrations
{
    /// <inheritdoc />
    public partial class EtsImportMappings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EtsImportMapping",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EntityId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ParentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EntityType = table.Column<string>(type: "TEXT", nullable: false),
                    KeyKind = table.Column<string>(type: "TEXT", nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EtsImportMapping", x => x.Id);
                    table.CheckConstraint("CK_EtsImportMapping_Identity", "length(trim(ExternalId)) > 0 AND (EntityType <> 'Project' OR (EntityId = ProjectId AND ParentId = ProjectId))");
                    table.ForeignKey(
                        name: "FK_EtsImportMapping_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EtsImportMapping_EntityId_EntityType_ProjectId",
                table: "EtsImportMapping",
                columns: new[] { "EntityId", "EntityType", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EtsImportMapping_ProjectId_EntityType_ParentId_KeyKind_ExternalId",
                table: "EtsImportMapping",
                columns: new[] { "ProjectId", "EntityType", "ParentId", "KeyKind", "ExternalId" },
                unique: true);
            // The mapping is a one-way mirror while the legacy columns still exist.
            // SQLite executes these writes in the same transaction as the import.
            migrationBuilder.Sql("""
                CREATE TRIGGER CheckEtsSource BEFORE INSERT ON EtsImportMapping
                WHEN NEW.EntityType = 'Project' AND EXISTS (
                    SELECT 1 FROM EtsImportMapping WHERE ProjectId = NEW.ProjectId
                    AND EntityType = 'Project' AND ExternalId <> NEW.ExternalId)
                BEGIN
                    SELECT RAISE(ABORT, 'Conflicting ETS source project IDs');
                END;

                CREATE TRIGGER CheckEtsScope BEFORE INSERT ON EtsImportMapping
                WHEN EXISTS (SELECT 1 FROM EtsImportMapping WHERE ProjectId = NEW.ProjectId
                    AND EntityType = NEW.EntityType AND ParentId = NEW.ParentId AND KeyKind = NEW.KeyKind
                    AND ExternalId = NEW.ExternalId AND EntityId <> NEW.EntityId)
                BEGIN
                    SELECT RAISE(ABORT, 'Ambiguous ETS mapping: ' || NEW.EntityType || ' ' || NEW.ExternalId
                        || ' in project ' || NEW.ProjectId || ', parent ' || NEW.ParentId);
                END;
                """);

            foreach (var source in Sources)
                Install(migrationBuilder, source);
        }

        // Projects have one source across all revisions. For older projects with no
        // import history we wait for the confirmed first link instead of guessing.
        private sealed record Source(string Table, string Type, string Project, string Parent,
            string[] Keys, string Entity = "s.Id");

        private const string SiteProject = "(SELECT ProjectId FROM KnxInstallations WHERE Id = s.InstallationId)";
        private const string LineProject = """
            (SELECT i.ProjectId FROM KnxLines l JOIN KnxInstallations i ON i.Id = l.InstallationId WHERE l.Id = s.LineId)
            """;

        private static readonly Source[] Sources =
        [
            new("KnxImportRuns", "Project", "s.ProjectId", "s.ProjectId", ["SourceId"], "s.ProjectId"),
            new("ProjectItems", "Space", "s.ProjectId", "s.ProjectId", ["EtsSpaceKey"]),
            new("KnxInstallations", "Site", "s.ProjectId", "s.ProjectId", ["ExternalId"]),
            new("KnxProducts", "Product", "s.ProjectId", "s.ProjectId", ["ExternalId"]),
            new("KnxApplications", "Application", "s.ProjectId", "s.ProjectId", ["ExternalId"]),
            new("KnxAreas", "Area", SiteProject, "s.InstallationId", ["ExternalId", "Puid"]),
            new("KnxLines", "Line", SiteProject, "s.AreaId", ["ExternalId", "Puid"]),
            new("KnxSegments", "Segment", LineProject, "s.LineId", ["ExternalId", "Puid"]),
            new("KnxParticipants", "Participant", "s.ProjectId", "s.InstallationId", ["ExternalId", "UniqueId", "Puid"]),
            new("KnxChannels", "Channel", SiteProject, "s.ParticipantId", ["ExternalId"]),
            new("KnxComObjects", "Object", SiteProject, "s.ParticipantId", ["ExternalId"]),
            new("KnxGroupRanges", "Range", SiteProject, "s.InstallationId", ["ExternalId"]),
            new("KnxGroupAddresses", "Address", SiteProject, "s.InstallationId", ["ExternalId"]),
            new("KnxFunctionType", "FunctionType", SiteProject, "s.InstallationId", ["ExternalId"]),
            new("BuildingFunctions", "Function", "s.ProjectId", "s.InstallationId", ["ExternalId"])
        ];

        // EF stores SQLite GUIDs as uppercase, hyphenated text.
        private const string NewId = """
            hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) ||
            '-' || hex(randomblob(2)) || '-' || hex(randomblob(6))
            """;

        private static void Install(MigrationBuilder builder, Source source)
        {
            var (table, type, project, parent, keys, entity) = source;
            var kind = "CASE " + string.Join(" ", keys.Select(k =>
                $"WHEN length(trim(s.{k})) > 0 THEN '{k}'")) + " END";
            var value = "CASE " + string.Join(" ", keys.Select(k =>
                $"WHEN length(trim(s.{k})) > 0 THEN s.{k}")) + " END";
            string Insert(string filter) => $"""
                INSERT INTO EtsImportMapping (Id, ProjectId, EntityId, ParentId, EntityType, KeyKind, ExternalId)
                SELECT {NewId}, {project}, {entity}, {parent}, '{type}', {kind}, {value}
                FROM {table} s WHERE {filter} AND ({kind}) IS NOT NULL
                ON CONFLICT(EntityId, EntityType, ProjectId) DO UPDATE SET
                    ParentId = excluded.ParentId, KeyKind = excluded.KeyKind, ExternalId = excluded.ExternalId;
                """;

            builder.Sql($"""
                {Insert("1")}
                CREATE TRIGGER Map{type}Insert AFTER INSERT ON {table}
                BEGIN
                    {Insert("s.Id = NEW.Id")}
                END;
                """);

            // Import runs are append-only. Removing a history entry does not unlink the project.
            if (type == "Project") return;
            var columns = keys.Append(parent[2..]).Distinct().ToArray();
            var changed = string.Join(" OR ", columns.Select(c => $"OLD.{c} IS NOT NEW.{c}"));
            var empty = string.Join(" AND ", keys.Select(c => $"coalesce(trim(NEW.{c}), '') = ''"));
            builder.Sql($"""
                CREATE TRIGGER Map{type}Update AFTER UPDATE OF {string.Join(", ", columns)} ON {table}
                WHEN {changed}
                BEGIN
                    DELETE FROM EtsImportMapping WHERE EntityId = OLD.Id AND EntityType = '{type}' AND ({empty});
                    {Insert("s.Id = NEW.Id")}
                END;
                CREATE TRIGGER Map{type}Delete AFTER DELETE ON {table}
                BEGIN
                    DELETE FROM EtsImportMapping WHERE EntityId = OLD.Id AND EntityType = '{type}';
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var source in Sources)
            {
                migrationBuilder.Sql($"DROP TRIGGER Map{source.Type}Insert;");
                if (source.Type == "Project") continue;
                migrationBuilder.Sql($"DROP TRIGGER Map{source.Type}Update; DROP TRIGGER Map{source.Type}Delete;");
            }
            migrationBuilder.DropTable(
                name: "EtsImportMapping");
        }
    }
}
