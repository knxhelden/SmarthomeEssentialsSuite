using KnxHelden.SHES.Models.Entities.Knx;
﻿using KnxHelden.SHES.Models.Entities;
using Microsoft.EntityFrameworkCore;
using System;

namespace KnxHelden.SHES.Data
{
    public class ShesDbContext : DbContext
    {
        public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
            options.UseSqlite(connectionString)
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                .UseLazyLoadingProxies();

        public DbSet<EtsImportMapping> EtsImportMappings { get; set; }
        public DbSet<KnxImportRun> KnxImportRuns { get; set; }
        public DbSet<BuildingFunction> BuildingFunctions { get; set; }
        public DbSet<KnxSegment> KnxSegments { get; set; }
        public DbSet<KnxAdditionalAddress> KnxAdditionalAddresses { get; set; }
        public DbSet<KnxProductInfo> KnxProducts { get; set; }
        public DbSet<PersonalProductRule> PersonalProductRules { get; set; }
        public DbSet<KnxApplication> KnxApplications { get; set; }
        public DbSet<KnxInstallation> KnxInstallations { get; set; }
        public DbSet<KnxArea> KnxAreas { get; set; }
        public DbSet<KnxLine> KnxLines { get; set; }
        public DbSet<KnxParticipant> KnxParticipants { get; set; }
        public DbSet<KnxChannel> KnxChannels { get; set; }
        public DbSet<KnxComObject> KnxComObjects { get; set; }
        public DbSet<KnxGroupRange> KnxGroupRanges { get; set; }
        public DbSet<KnxGroupAddress> KnxGroupAddresses { get; set; }
        public DbSet<KnxAssociation> KnxAssociations { get; set; }
        public DbSet<KnxDpt> KnxDpts { get; set; }

        public DbSet<Project> Projects { get; set; }

        public DbSet<Manufacturer> Manufacturers { get; set; }

        public DbSet<Building> Buildings { get; set; }

        public DbSet<ProjectItem> ProjectItems { get; set; }

        public DbSet<BuildingPart> BuildingParts { get; set; }

        public DbSet<Floor> Floors { get; set; }

        public DbSet<Corridor> Corridors { get; set; }

        public DbSet<Cabinet> Cabinets { get; set; }

        public DbSet<Stair> Stairs { get; set; }

        public DbSet<Room> Rooms { get; set; }

        public DbSet<Device> Devices { get; set; }

        public DbSet<BinaryInput> BinaryInputs { get; set; }

        public DbSet<BlindActuator> BlindActuators { get; set; }

        public DbSet<BusPowerSupply> BusPowerSupplies { get; set; }

        public DbSet<DimmingActuator> DimmingActuators { get; set; }

        public DbSet<HeatingActuator> HeatingActuators { get; set; }

        public DbSet<SwitchingActuator> SwitchingActuators { get; set; }

        public ShesDbContext(DbContextOptions<ShesDbContext> options) : base(options) { }

        /// <summary>
        /// Override this method to further configure the model that was discovered by convention from the entity types
        /// exposed in <see cref="T:Microsoft.EntityFrameworkCore.DbSet`1">DbSet</see> properties on your derived context. The resulting model may be cached
        /// and re-used for subsequent instances of your derived context.
        /// </summary>
        /// <param name="modelBuilder">
        /// The builder being used to construct the model for this context. Databases (and other extensions) typically
        /// define extension methods on this object that allow you to configure aspects of the model that are specific
        /// to a given database.
        /// </param>
        /// <remarks>
        ///   <para>
        /// If a model is explicitly set on the options for this context (via <see cref="M:Microsoft.EntityFrameworkCore.DbContextOptionsBuilder.UseModel(Microsoft.EntityFrameworkCore.Metadata.IModel)">UseModel(Microsoft.EntityFrameworkCore.Metadata.IModel)</see>)
        /// then this method will not be run.
        /// </para>
        ///   <para>
        /// See <a href="https://aka.ms/efcore-docs-modeling">Modeling entity types and relationships</a> for more information.
        /// </para>
        /// </remarks>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PersonalProductRule>()
                .HasKey(r => new { r.ManufacturerId, r.OrderNumber });
            modelBuilder.Entity<PersonalProductRule>().HasOne<Manufacturer>().WithMany()
                .HasForeignKey(r => r.ManufacturerId).OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Project>().ToTable("Projects")
                .HasMany(project => project.Items)
                .WithOne(item => item.Project)
                .HasForeignKey(item => item.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Manufacturer>().ToTable("Manufacturers")
                .HasMany(manufacturer => manufacturer.Devices)
                .WithOne(device => device.Manufacturer)
                .HasForeignKey(device => device.ManufacturerId)
                .OnDelete(DeleteBehavior.ClientSetNull);

            modelBuilder.Entity<ProjectItem>().ToTable("ProjectItems")
                .HasMany(projectItem => projectItem.Children)
                .WithOne(projectItem => projectItem.Parent)
                .HasForeignKey(x => new { x.ProjectId, x.ParentId })
                .HasPrincipalKey(x => new { x.ProjectId, x.Id })
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.ConfigureKnx();

            modelBuilder.Entity<Building>().ToTable("Buildings");

            modelBuilder.Entity<BuildingPart>().ToTable("BuildingParts");

            modelBuilder.Entity<Cabinet>().ToTable("Cabinets");

            modelBuilder.Entity<Corridor>().ToTable("Corridors");

            modelBuilder.Entity<Device>().ToTable("Devices");

            modelBuilder.Entity<Floor>().ToTable("Floors");

            modelBuilder.Entity<Room>().ToTable("Rooms");

            modelBuilder.Entity<Stair>().ToTable("Stairs");

            modelBuilder.Entity<BinaryInput>().ToTable("BinaryInputs");

            modelBuilder.Entity<BlindActuator>().ToTable("BlindActuators");

            modelBuilder.Entity<BusPowerSupply>().ToTable("BusPowerSupplys");

            modelBuilder.Entity<DimmingActuator>().ToTable("DimmingActuators");

            modelBuilder.Entity<HeatingActuator>().ToTable("HeatingActuators");

            modelBuilder.Entity<SwitchingActuator>().ToTable("SwitchingActuators");

            // Add seed data
            SeedManufacturers(modelBuilder);

            base.OnModelCreating(modelBuilder);
        }

        /// <summary>
        /// Prefilled manufacturer table with data
        /// </summary>
        /// <param name="modelBuilder">The model builder.</param>
        private void SeedManufacturers(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Manufacturer>().HasData(
                new Manufacturer()
                {
                    Id = new Guid("9a644771-78cf-4088-aa18-29575d0d643c"),
                    Name = "MDT"
                },
                new Manufacturer()
                {
                    Id = new Guid("0cf31014-48d7-4d3e-8596-ba88e7a90213"),
                    Name = "Siemens"
                });
        }
    }
}
