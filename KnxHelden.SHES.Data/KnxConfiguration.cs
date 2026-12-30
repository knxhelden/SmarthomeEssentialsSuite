using System;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Entities.Knx;
using Microsoft.EntityFrameworkCore;

namespace KnxHelden.SHES.Data;

internal static class KnxConfiguration
{
    internal static void ConfigureKnx(this ModelBuilder model)
    {
        model.Entity<Manufacturer>().HasIndex(x => x.KnxRefId).IsUnique();
        model.Entity<Manufacturer>().PrimitiveCollection(x => x.Aliases).IsRequired().HasDefaultValueSql("'[]'");
        var installation = model.Entity<KnxInstallation>();
        installation.HasOne(x => x.Project).WithMany(x => x.KnxInstallations)
            .HasForeignKey(x => x.ProjectId);
        installation.ToTable(t => t.HasCheckConstraint("CK_AddressStyle", "AddressStyle BETWEEN 0 AND 2"));

        var mapping = model.Entity<EtsImportMapping>();
        mapping.ToTable("EtsImportMapping", t => t.HasCheckConstraint("CK_EtsImportMapping_Identity",
            "length(trim(ExternalId)) > 0 AND (EntityType <> 'Project' OR (EntityId = ProjectId AND ParentId = ProjectId))"));
        mapping.HasOne<Project>().WithMany().HasForeignKey(m => m.ProjectId).OnDelete(DeleteBehavior.Cascade);
        mapping.HasIndex(m => new { m.EntityId, m.EntityType, m.ProjectId }).IsUnique();
        mapping.HasIndex(m => new { m.ProjectId, m.EntityType, m.ParentId, m.KeyKind, m.ExternalId }).IsUnique();

        var run = model.Entity<KnxImportRun>();
        run.HasOne<Project>().WithMany(x => x.KnxImports).HasForeignKey(x => x.ProjectId);
        run.HasIndex(x => new { x.ProjectId, x.Revision }).IsUnique();

        var type = model.Entity<KnxFunctionType>();
        type.HasOne<KnxInstallation>().WithMany(i => i.FunctionTypes).HasForeignKey(t => t.InstallationId);
        type.HasIndex(t => new { t.InstallationId, t.ExternalId }).IsUnique();

        var function = model.Entity<BuildingFunction>();
        function.HasIndex(f => new { f.InstallationId, f.ExternalId }).IsUnique();
        function.HasOne(f => f.FunctionType).WithMany()
            .HasForeignKey(f => new { f.InstallationId, f.FunctionTypeId })
            .HasPrincipalKey(t => new { t.InstallationId, t.Id }).OnDelete(DeleteBehavior.NoAction);
        function.HasOne<KnxInstallation>().WithMany(i => i.Functions)
            .HasForeignKey(x => new { x.ProjectId, x.InstallationId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id });
        function.HasOne<ProjectItem>().WithMany()
            .HasForeignKey(x => new { x.ProjectId, x.LocationId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        function.HasIndex(x => new { x.InstallationId, x.SuggestionKey }).IsUnique();
        function.Property(x => x.Status).HasConversion<string>();

        var binding = model.Entity<KnxSignalBinding>();
        binding.HasOne<BuildingFunction>().WithMany(f => f.Bindings)
            .HasForeignKey(x => new { x.InstallationId, x.FunctionId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });
        binding.HasOne(b => b.GroupAddress).WithMany()
            .HasForeignKey(x => new { x.InstallationId, x.GroupAddressId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        binding.HasOne<KnxAssociation>().WithMany()
            .HasForeignKey(x => new { x.ComObjectId, x.GroupAddressId }).OnDelete(DeleteBehavior.NoAction);
        binding.HasOne<KnxDpt>().WithMany().HasForeignKey(x => x.DptId).OnDelete(DeleteBehavior.NoAction);
        binding.HasIndex(x => new { x.FunctionId, x.Role, x.GroupAddressId }).IsUnique();
        binding.HasIndex(x => new { x.FunctionId, x.Role }).IsUnique().HasFilter("IsTarget = 1");

        var port = model.Entity<FunctionPort>();
        port.HasOne<BuildingFunction>().WithMany(f => f.Ports)
            .HasForeignKey(x => new { x.InstallationId, x.FunctionId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });
        port.HasOne<KnxParticipant>().WithMany()
            .HasForeignKey(x => new { x.InstallationId, x.ParticipantId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        port.HasOne<KnxChannel>().WithMany()
            .HasForeignKey(x => new { x.ParticipantId, x.ChannelId })
            .HasPrincipalKey(x => new { x.ParticipantId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        port.HasIndex(x => new { x.FunctionId, x.ParticipantId, x.Output }).IsUnique();

        var area = model.Entity<KnxArea>();
        area.HasIndex(x => new { x.InstallationId, x.Number }).IsUnique();
        area.ToTable(t => t.HasCheckConstraint("CK_AreaNumber", "Number BETWEEN 0 AND 15"));

        var line = model.Entity<KnxLine>();
        line.HasIndex(x => new { x.AreaId, x.Number }).IsUnique();
        line.HasOne(x => x.Area).WithMany(x => x.Lines)
            .HasForeignKey(x => new { x.InstallationId, x.AreaId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });
        line.ToTable(t => t.HasCheckConstraint("CK_LineNumber", "Number BETWEEN 0 AND 15"));

        var segment = model.Entity<KnxSegment>();
        segment.HasIndex(x => new { x.LineId, x.Number }).IsUnique();
        segment.ToTable(t => t.HasCheckConstraint("CK_SegmentNumber", "Number BETWEEN 0 AND 127"));
        var product = model.Entity<KnxProductInfo>();
        product.HasIndex(x => new { x.ProjectId, x.ExternalId }).IsUnique();
        model.Entity<KnxApplication>().HasIndex(x => new { x.ProjectId, x.ExternalId }).IsUnique();
        model.Entity<KnxAdditionalAddress>().ToTable(t =>
            t.HasCheckConstraint("CK_AdditionalAddress", "Number BETWEEN 0 AND 255"));

        var participant = model.Entity<KnxParticipant>();
        participant.HasOne(x => x.Product).WithMany()
            .HasForeignKey(x => new { x.ProjectId, x.ProductId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        participant.HasOne(x => x.Segment).WithMany()
            .HasForeignKey(x => new { x.LineId, x.SegmentId })
            .HasPrincipalKey(x => new { x.LineId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        participant.ToTable(t => t.HasCheckConstraint("CK_ParticipantSegment", "SegmentId IS NULL OR LineId IS NOT NULL"));
        participant.Property(x => x.ApplicationRefIds).HasDefaultValueSql("'[]'");
        participant.HasOne(x => x.Installation).WithMany(x => x.Participants)
            .HasForeignKey(x => new { x.ProjectId, x.InstallationId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id });
        // TPT stores the project key on ProjectItems and the device type on Devices.
        participant.HasOne<ProjectItem>().WithMany()
            .HasForeignKey(x => new { x.ProjectId, x.DeviceId })
            .HasPrincipalKey(x => new { x.ProjectId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        participant.HasOne(x => x.Device).WithMany(x => x.KnxParticipants)
            .HasForeignKey(x => x.DeviceId);
        participant.HasOne(x => x.Line).WithMany()
            .HasForeignKey(x => new { x.InstallationId, x.LineId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        participant.HasIndex(x => new { x.LineId, x.Number }).IsUnique();
        participant.ToTable(t => t.HasCheckConstraint("CK_ParticipantNumber",
            "Number IS NULL OR (LineId IS NOT NULL AND Number BETWEEN 0 AND 255 AND AddressIssue = 0)"));

        model.Entity<KnxChannel>().HasOne(x => x.Participant).WithMany(x => x.Channels)
            .HasForeignKey(x => new { x.InstallationId, x.ParticipantId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });

        var obj = model.Entity<KnxComObject>();
        obj.HasOne(x => x.Participant).WithMany(x => x.Objects)
            .HasForeignKey(x => new { x.InstallationId, x.ParticipantId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });
        obj.HasOne(x => x.Channel).WithMany()
            .HasForeignKey(x => new { x.ParticipantId, x.ChannelId })
            .HasPrincipalKey(x => new { x.ParticipantId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        // ETS references on the same device can resolve to the same object number.
        obj.HasIndex(x => new { x.ParticipantId, x.Number });
        obj.HasMany(x => x.DatapointTypes).WithMany().UsingEntity("KnxObjectDpts");
        obj.ToTable(t => t.HasCheckConstraint("CK_Object", "Number >= 0 AND BitLength > 0"));

        var range = model.Entity<KnxGroupRange>();
        range.HasOne(x => x.Parent).WithMany(x => x.Children)
            .HasForeignKey(x => new { x.InstallationId, x.ParentId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        range.ToTable(t => t.HasCheckConstraint("CK_Range",
            "ParentId <> Id AND Start BETWEEN 0 AND 65535 AND End BETWEEN 0 AND 65535 AND Start <= End"));

        var address = model.Entity<KnxGroupAddress>();
        address.HasOne(x => x.Range).WithMany()
            .HasForeignKey(x => new { x.InstallationId, x.RangeId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id }).OnDelete(DeleteBehavior.NoAction);
        address.Property(x => x.Address).HasConversion(x => x.Value, x => new KnxGroupAddressValue(x));
        address.HasIndex(x => new { x.InstallationId, x.Address }).IsUnique();
        address.HasMany(x => x.DatapointTypes).WithMany().UsingEntity("KnxAddressDpts");
        address.ToTable(t => t.HasCheckConstraint("CK_GroupAddress", "Address BETWEEN 1 AND 65535"));

        var link = model.Entity<KnxAssociation>();
        link.HasKey(x => new { x.ComObjectId, x.GroupAddressId });
        link.HasOne(x => x.ComObject).WithMany(x => x.Associations)
            .HasForeignKey(x => new { x.InstallationId, x.ComObjectId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });
        link.HasOne(x => x.GroupAddress).WithMany(x => x.Associations)
            .HasForeignKey(x => new { x.InstallationId, x.GroupAddressId })
            .HasPrincipalKey(x => new { x.InstallationId, x.Id });
        link.HasIndex(x => x.ComObjectId).IsUnique().HasFilter("IsSending = 1");

        var dpt = model.Entity<KnxDpt>();
        // Initial catalog for switching, blinds, brightness and temperature.
        // The numeric code, not the label, is the lookup key for future imports.
        dpt.HasData(
            new { Id = new Guid("9065741d-b0be-4b11-bb4d-000000010001"), Main = 1, Sub = 1, Name = "Schalten", BitLength = 1 },
            new { Id = new Guid("9065741d-b0be-4b11-bb4d-000000010007"), Main = 1, Sub = 7, Name = "Schritt", BitLength = 1 },
            new { Id = new Guid("9065741d-b0be-4b11-bb4d-000000010008"), Main = 1, Sub = 8, Name = "Auf/Ab", BitLength = 1 },
            new { Id = new Guid("9065741d-b0be-4b11-bb4d-000000030007"), Main = 3, Sub = 7, Name = "Relatives Dimmen", BitLength = 4 },
            new { Id = new Guid("9065741d-b0be-4b11-bb4d-000000050001"), Main = 5, Sub = 1, Name = "Prozentwert", BitLength = 8 },
            new { Id = new Guid("9065741d-b0be-4b11-bb4d-000000090001"), Main = 9, Sub = 1, Name = "Temperatur", BitLength = 16 });
        dpt.HasIndex(x => new { x.Main, x.Sub }).IsUnique();
        dpt.HasIndex(x => x.Main).IsUnique().HasFilter("Sub IS NULL");
        dpt.ToTable(t => t.HasCheckConstraint("CK_Dpt",
            "Main BETWEEN 1 AND 65535 AND Sub BETWEEN 0 AND 65535 AND BitLength > 0"));
    }
}
