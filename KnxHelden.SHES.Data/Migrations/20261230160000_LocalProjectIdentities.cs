using System;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KnxHelden.SHES.Data.Migrations;

public partial class LocalProjectIdentities : Migration
{
    // Native DROP COLUMN preserves foreign keys and the mapping cleanup triggers.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Validate conflicting relationships before detaching source identifiers.
        CREATE TEMP TABLE IdentityCheck (Valid INTEGER NOT NULL CONSTRAINT InvalidImportRelationship CHECK(Valid = 1));
        INSERT INTO IdentityCheck SELECT 0 FROM KnxParticipants d JOIN KnxProducts p
            ON p.ProjectId=d.ProjectId AND p.ExternalId=d.ProductRefId
            WHERE d.ProductId IS NOT NULL AND d.ProductId<>p.Id;
        INSERT INTO IdentityCheck SELECT 0 FROM KnxImportRuns r JOIN EtsImportMapping m
            ON m.ProjectId=r.ProjectId AND m.EntityType='Project'
            WHERE r.SourceId<>m.ExternalId AND lower(r.SourceId)<>lower(r.ProjectId);
        INSERT INTO IdentityCheck SELECT 0 FROM KnxProducts
            WHERE NOT json_valid(coalesce(HardwareProgramsJson,'[]')) OR NOT json_valid(coalesce(CatalogItemsJson,'[]'));

        -- Keep reviewable legacy rules together without retaining their manufacturer keys.
        ALTER TABLE LegacyProductRules ADD COLUMN SuggestedName TEXT;
        CREATE TEMP TABLE ReviewOwners AS
        WITH names AS (
            SELECT KnxRefId AS ref, Name FROM Manufacturers
            UNION SELECT ManufacturerRefId, ManufacturerName FROM KnxProducts
        ), owners AS (SELECT DISTINCT ManufacturerId FROM LegacyProductRules)
        SELECT ManufacturerId, 'Review-' || row_number() OVER (ORDER BY ManufacturerId) AS token,
            (SELECT CASE WHEN count(DISTINCT trim(Name) COLLATE NOCASE)=1 THEN min(trim(Name)) END
             FROM names WHERE ref=ManufacturerId AND length(trim(Name))>0 AND trim(Name)<>ref) AS proposed
        FROM owners;
        UPDATE LegacyProductRules AS r SET (ManufacturerId,SuggestedName)=
            (SELECT token,proposed FROM ReviewOwners WHERE ManufacturerId=r.ManufacturerId);
        DELETE FROM LegacySuggestions WHERE ManufacturerId NOT IN (SELECT ManufacturerId FROM ReviewOwners);
        UPDATE LegacySuggestions AS q SET ManufacturerId=(SELECT token FROM ReviewOwners WHERE ManufacturerId=q.ManufacturerId),
            RequestId=lower(hex(randomblob(16)));
        DROP TABLE ReviewOwners;

        -- Resolve the old product fallback and the active program in the same project.
        UPDATE KnxParticipants AS d SET ProductId=(SELECT p.Id FROM KnxProducts p
            WHERE p.ProjectId=d.ProjectId AND p.ExternalId=d.ProductRefId) WHERE ProductId IS NULL;
        CREATE TEMP TABLE ProgramSlots(Product TEXT, Ref TEXT, Slot TEXT, PRIMARY KEY(Product,Ref));
        INSERT INTO ProgramSlots SELECT p.Id, j.value->>'Id', lower(p.Id)||'/'||j.key
            FROM KnxProducts p, json_each(p.HardwareProgramsJson) j;
        INSERT OR IGNORE INTO ProgramSlots SELECT p.Id, j.value->>'HardwareProgramId', lower(p.Id)||'/catalog/'||j.key
            FROM KnxProducts p, json_each(p.CatalogItemsJson) j WHERE j.value->>'HardwareProgramId' IS NOT NULL;

        UPDATE KnxParticipants AS d SET
            HardwareProgramRefId=(SELECT Slot FROM ProgramSlots WHERE Product=d.ProductId AND Ref=d.HardwareProgramRefId),
            ApplicationRefIds=(SELECT json_group_array(lower(a.Id)) FROM json_each(
                CASE WHEN json_array_length(d.ApplicationRefIds)>0 THEN d.ApplicationRefIds
                     ELSE json_array(d.ApplicationRefId) END) j
                JOIN KnxApplications a ON a.ProjectId=d.ProjectId AND a.ExternalId=j.value);

        UPDATE KnxProducts AS p SET
            HardwareProgramsJson=(SELECT json_group_array(json_object(
                'Id',lower(p.Id)||'/'||j.key,'MediumTypes',NULL,
                'ApplicationIds',json((SELECT json_group_array(lower(a.Id)) FROM json_each(j.value,'$.ApplicationIds') refs
                    JOIN KnxApplications a ON a.ProjectId=p.ProjectId AND a.ExternalId=refs.value))))
                FROM json_each(p.HardwareProgramsJson) j),
            CatalogItemsJson=(SELECT json_group_array(json_object('Id',cast(j.key AS TEXT),'Name',j.value->>'Name',
                'Number',j.value->>'Number','Description',j.value->>'Description',
                'HardwareProgramId',(SELECT Slot FROM ProgramSlots WHERE Product=p.Id AND Ref=j.value->>'HardwareProgramId')))
                FROM json_each(p.CatalogItemsJson) j);
        DROP TABLE ProgramSlots;
        UPDATE KnxInstallations AS i SET DefaultLineRefId=(SELECT l.Id FROM KnxLines l WHERE l.InstallationId=i.Id
            AND (l.ExternalId=i.DefaultLineRefId OR lower(l.Id)=lower(i.DefaultLineRefId)));

        ALTER TABLE KnxFunctionType ADD COLUMN StandardType INTEGER NOT NULL DEFAULT 0;
        UPDATE KnxFunctionType AS t SET StandardType=CASE ExternalId
            WHEN 'FT-1' THEN 1 WHEN 'FT-2' THEN 6 WHEN 'FT-3' THEN 7 WHEN 'FT-4' THEN 9 WHEN 'FT-5' THEN 9
            WHEN 'FT-6' THEN 6 WHEN 'FT-7' THEN 7 WHEN 'FT-8' THEN 8 WHEN 'FT-9' THEN 9 WHEN 'FT-10' THEN 10
            ELSE coalesce((SELECT CASE f.Kind WHEN 'LightSwitching' THEN 1 WHEN 'LightDimming' THEN 6
                WHEN 'SunProtection' THEN 7 WHEN 'HeatingSwitching' THEN 8 WHEN 'HeatingContinuous' THEN 9
                WHEN 'SocketSwitching' THEN 10 ELSE 0 END FROM BuildingFunctions f WHERE f.FunctionTypeId=t.Id LIMIT 1),0) END;
        UPDATE BuildingFunctions AS f SET Kind=CASE (SELECT StandardType FROM KnxFunctionType WHERE Id=f.FunctionTypeId)
            WHEN 1 THEN 'LightSwitching' WHEN 6 THEN 'LightDimming' WHEN 7 THEN 'SunProtection'
            WHEN 8 THEN 'HeatingSwitching' WHEN 9 THEN 'HeatingContinuous' WHEN 10 THEN 'SocketSwitching'
            ELSE 'Custom' END WHERE Kind LIKE 'FT-%';
        UPDATE BuildingFunctions SET SuggestionKey=lower(Id) WHERE SuggestionKey IS NOT NULL;
        UPDATE BuildingFunctions SET Name=Kind WHERE Name=ExternalId;
        UPDATE KnxFunctionType SET Name=NULL WHERE Name=ExternalId;
        UPDATE KnxProducts SET Name=NULL WHERE Name=ExternalId;
        UPDATE KnxProducts SET ManufacturerName=NULL WHERE trim(ManufacturerName)=ManufacturerRefId
            OR upper(trim(ManufacturerName)) GLOB 'M-[0-9A-F][0-9A-F][0-9A-F][0-9A-F]';
        UPDATE KnxProducts SET HardwareName=NULL WHERE HardwareName=HardwareRefId;
        UPDATE KnxApplications SET Name=NULL WHERE Name=ExternalId;
        UPDATE ProjectItems AS i SET Name='KNX' WHERE EXISTS (
            SELECT 1 FROM KnxParticipants d WHERE d.DeviceId=i.Id AND d.ExternalId=i.Name)
            OR substr(EtsSpaceKey,-length(Name)-1)='/'||Name AND instr(EtsSpaceKey,'/~')=0;
        UPDATE Projects AS p SET Number=lower(replace(Id,'-','')) WHERE EXISTS
            (SELECT 1 FROM KnxImportRuns r WHERE r.ProjectId=p.Id AND r.SourceId=p.Number);
        UPDATE Projects AS p SET Name='KNX' WHERE EXISTS
            (SELECT 1 FROM KnxImportRuns r WHERE r.ProjectId=p.Id AND r.SourceId=p.Name);

        -- Old manifests used source paths as keys and sometimes as fallback labels.
        -- Keep local stamps, relationship IDs, activity and source names needed for merge.
        CREATE INDEX MigrationReference ON EtsImportMapping(ProjectId,ExternalId);
        UPDATE KnxImportRuns SET SourceName='KNX' WHERE SourceName=SourceId;
        UPDATE KnxImportRuns AS r SET Manifest=json_object(
            'MigratedMappings',json((SELECT json_group_array(m.Id) FROM EtsImportMapping m WHERE m.ProjectId=r.ProjectId)),
            'Rows',json((SELECT json_group_object(
                lower(replace(j.value->>'Id','-','')) ||
                coalesce('/'||lower(replace(j.value->>'LinkedAddress','-','')),''),
                json_set(j.value,'$.Label','KNX','$.Name',CASE WHEN EXISTS
                    (SELECT 1 FROM EtsImportMapping m WHERE m.ProjectId=r.ProjectId AND m.ExternalId=j.value->>'Name')
                    THEN NULL ELSE j.value->>'Name' END))
                FROM json_each(r.Manifest) j))),
            Summary=cast((SELECT count(*) FROM json_each(r.Manifest)) AS TEXT)
            WHERE json_type(Manifest,'$.Rows') IS NULL;
        DROP INDEX MigrationReference;
        INSERT INTO IdentityCheck SELECT 0 FROM pragma_foreign_key_check;
        DROP TABLE IdentityCheck;

        -- The unique scope index already rejects duplicates. Retire the redundant
        -- diagnostic trigger which included source IDs in SQLite error messages.
        DROP TRIGGER CheckEtsScope;
        DROP INDEX IX_Manufacturers_KnxRefId;
        DROP INDEX IX_KnxProducts_ProjectId_ExternalId;
        DROP INDEX IX_KnxFunctionType_InstallationId_ExternalId;
        DROP INDEX IX_KnxApplications_ProjectId_ExternalId;
        DROP INDEX IX_BuildingFunctions_InstallationId_ExternalId;
        ALTER TABLE ProjectItems DROP COLUMN EtsSpaceKey;
        ALTER TABLE Manufacturers DROP COLUMN KnxRefId;
        ALTER TABLE KnxSegments DROP COLUMN ExternalId;
        ALTER TABLE KnxSegments DROP COLUMN MediumRefId;
        ALTER TABLE KnxSegments DROP COLUMN Puid;
        ALTER TABLE KnxProducts DROP COLUMN ExternalId;
        ALTER TABLE KnxProducts DROP COLUMN HardwareRefId;
        ALTER TABLE KnxProducts DROP COLUMN ManufacturerRefId;
        ALTER TABLE KnxParticipants DROP COLUMN ApplicationRefId;
        ALTER TABLE KnxParticipants DROP COLUMN ExternalId;
        ALTER TABLE KnxParticipants DROP COLUMN ProductRefId;
        ALTER TABLE KnxParticipants DROP COLUMN Puid;
        ALTER TABLE KnxLines DROP COLUMN ExternalId;
        ALTER TABLE KnxLines DROP COLUMN MediumRefId;
        ALTER TABLE KnxLines DROP COLUMN Puid;
        ALTER TABLE KnxImportRuns DROP COLUMN SourceId;
        ALTER TABLE KnxGroupRanges DROP COLUMN ExternalId;
        ALTER TABLE KnxGroupAddresses DROP COLUMN ExternalId;
        ALTER TABLE KnxFunctionType DROP COLUMN ExternalId;
        ALTER TABLE KnxComObjects DROP COLUMN ExternalId;
        ALTER TABLE KnxChannels DROP COLUMN ExternalId;
        ALTER TABLE KnxAreas DROP COLUMN ExternalId;
        ALTER TABLE KnxAreas DROP COLUMN Puid;
        ALTER TABLE KnxApplications DROP COLUMN ExternalId;
        ALTER TABLE KnxApplications DROP COLUMN MaskVersion;
        ALTER TABLE BuildingFunctions DROP COLUMN ExternalId;
        ALTER TABLE KnxParticipants DROP COLUMN UniqueId;
        ALTER TABLE KnxInstallations DROP COLUMN ExternalId;
        ALTER TABLE KnxParticipants RENAME COLUMN HardwareProgramRefId TO ProgramKey;
        ALTER TABLE KnxParticipants RENAME COLUMN ApplicationRefIds TO ApplicationIds;
        ALTER TABLE KnxInstallations RENAME COLUMN DefaultLineRefId TO DefaultLineId;
        CREATE INDEX IX_KnxApplications_ProjectId ON KnxApplications(ProjectId);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Removed source identifiers cannot be reconstructed.");
}
