using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KnxHelden.SHES.Data.Migrations;

[DbContext(typeof(ShesDbContext))]
[Migration("20261230153000_ExplicitImportMappings")]
public sealed class ExplicitImportMappings : Migration
{
    protected override void Up(MigrationBuilder builder)
    {
        // Keep the delete triggers. New imports write the authoritative mappings explicitly.
        foreach (var type in new[] { "Project", "Space", "Site", "Product", "Application", "Area", "Line",
            "Segment", "Participant", "Channel", "Object", "Range", "Address", "FunctionType", "Function" })
        {
            builder.Sql($"DROP TRIGGER Map{type}Insert;");
            if (type != "Project") builder.Sql($"DROP TRIGGER Map{type}Update;");
        }
        builder.Sql("""
            CREATE TRIGGER DeleteParticipantIdentity AFTER DELETE ON KnxParticipants
            BEGIN
                DELETE FROM EtsImportMapping WHERE EntityType = 'ParticipantUnique' AND EntityId = OLD.Id;
            END;
            INSERT INTO EtsImportMapping (Id, ProjectId, EntityId, ParentId, EntityType, KeyKind, ExternalId)
            SELECT hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-' || hex(randomblob(2)) ||
                   '-' || hex(randomblob(2)) || '-' || hex(randomblob(6)),
                   ProjectId, Id, InstallationId, 'ParticipantUnique', 'UniqueId', UniqueId
            FROM KnxParticipants WHERE length(trim(UniqueId)) > 0 AND length(trim(ExternalId)) > 0;
            """);
    }

    protected override void Down(MigrationBuilder builder) =>
        throw new System.NotSupportedException("Local identities cannot be reverted to legacy ETS columns.");
}
