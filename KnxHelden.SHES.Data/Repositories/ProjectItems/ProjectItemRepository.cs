using KnxHelden.SHES.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Enumerations;
using System;
using KnxHelden.SHES.Models.Extensions;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Data.Repositories.ProjectItems
{
    public class ProjectItemRepository : Repository<ProjectItem>, IProjectItemRepository
    {
        #region --- Constructor ---

        /// <summary>Initializes a new instance of the <see cref="ProjectItemRepository" /> class.</summary>
        /// <param name="logger">The logger.</param>
        /// <param name="dbContext">The database context.</param>
        public ProjectItemRepository(ILogger<ProjectItemRepository> logger, ShesDbContext dbContext)
            : base(logger, dbContext)
        {
        }

        #endregion

        #region --- IProjectItemRepository ---

        private static readonly Type[] ContainerTypes =
            [typeof(Building), typeof(BuildingPart), typeof(Floor), typeof(Room),
             typeof(Corridor), typeof(Stair), typeof(Cabinet)];

        private static Type ContainerType(ProjectItem item) =>
            ContainerTypes.FirstOrDefault(t => t.IsInstanceOfType(item)) ?? typeof(ProjectItem);

        public IReadOnlyList<Type> GetContainerTypes(ProjectItem item)
        {
            var current = ContainerType(item);
            if (item is Device) return [];
            if (item is Cabinet { OrderNumber.Length: > 0 }) return [current];

            var items = _dbContext.ProjectItems.AsNoTracking();
            var allowed = item.ParentId is Guid parentId
                ? items.Single(p => p.Id == parentId).GetRestrictChildrenTypes() ?? []
                : ContainerTypes.ToList();
            // Include inactive ETS children, which the visible tree omits.
            var children = items.Where(p => p.ParentId == item.Id).ToList();
            return ContainerTypes.Where(allowed.Contains).Where(type =>
            {
                var target = (ProjectItem)Activator.CreateInstance(type);
                var childTypes = target.GetRestrictChildrenTypes();
                return children.All(child => childTypes?.Any(t => t.IsInstanceOfType(child)) == true);
            }).Prepend(current).Distinct().ToArray();
        }

        public Manufacturer ChangeManufacturer(Guid id, string name)
        {
            using var transaction = _dbContext.Database.BeginTransaction();
            var directory = new ManufacturerDirectory(_dbContext.Manufacturers.AsNoTracking().ToList());
            var match = directory.Resolve(name, out var manufacturer);
            if (manufacturer == null) return null;
            if (match == ManufacturerMatch.Created)
                _dbContext.Database.ExecuteSql($"INSERT INTO Manufacturers (Id, Name) VALUES ({manufacturer.Id}, {manufacturer.Name})");
            if (_dbContext.Database.ExecuteSql($"UPDATE Devices SET ManufacturerId = {manufacturer.Id} WHERE Id = {id}") != 1)
                throw new DbUpdateConcurrencyException();
            transaction.Commit();
            return manufacturer;
        }

        public void ChangeBusType(Guid id, BusType type)
        {
            if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
            if (_dbContext.Database.ExecuteSql($"UPDATE Devices SET BusType = {type} WHERE Id = {id}") != 1)
                throw new DbUpdateConcurrencyException();
        }

        public void ChangeDeviceType(Guid id, Models.Enumerations.DeviceType type)
        {
            if (!Enum.IsDefined(type)) throw new ArgumentOutOfRangeException(nameof(type));
            using var transaction = _dbContext.Database.BeginTransaction();
            var previous = _dbContext.Devices.AsNoTracking().Where(d => d.Id == id)
                .Select(d => new { d.Type, d.EtsInactive }).SingleOrDefault()
                ?? throw new DbUpdateConcurrencyException();
            if (_dbContext.Database.ExecuteSql($"""
                UPDATE Devices SET Type = {type}, TypeSource = {Models.Enumerations.DeviceTypeSource.Manual},
                    TypeConfidence = NULL, TypeStatus = {Models.Enumerations.DeviceTypeStatus.Matched}
                WHERE Id = {id}
                """) != 1)
                throw new DbUpdateConcurrencyException();
            if (!previous.EtsInactive && previous.Type != type && type != DeviceType.Unknown)
                Learn(new Dictionary<Guid, DeviceType> { [id] = type });
            transaction.Commit();
        }

        public void ApplyDeviceTypes(Guid projectId, IReadOnlyList<DeviceTypeUpdate> updates)
        {
            if (updates.Count == 0) return;
            using var transaction = _dbContext.Database.BeginTransaction();
            foreach (var update in updates)
            {
                var count = _dbContext.Database.ExecuteSql($"""
                    UPDATE Devices SET Type = {update.Type}, TypeSource = {update.Source},
                        TypeConfidence = {update.Confidence}, TypeStatus = {Models.Enumerations.DeviceTypeStatus.Matched}
                    WHERE Id = {update.Id} AND Type = {update.PreviousType} AND TypeSource IS {update.PreviousSource}
                        AND EXISTS (SELECT 1 FROM ProjectItems
                            WHERE Id = {update.Id} AND ProjectId = {projectId} AND EtsInactive = 0)
                    """);
                if (count != 1) throw new DbUpdateConcurrencyException();
            }
            Learn(updates.Where(u => u.Source == DeviceTypeSource.Manual && u.Type != DeviceType.Unknown &&
                u.Type != u.PreviousType).ToDictionary(u => u.Id, u => u.Type));
            transaction.Commit();
        }

        private void Learn(IReadOnlyDictionary<Guid, DeviceType> changes)
        {
            if (changes.Count == 0) return;
            var ids = changes.Keys.ToArray();
            var directory = new ManufacturerDirectory(_dbContext.Manufacturers.AsNoTracking().ToList());
            var participants = _dbContext.KnxParticipants.AsNoTrackingWithIdentityResolution()
                .Include(p => p.Device).ThenInclude(d => d.Manufacturer).Include(p => p.Product)
                .Where(p => ids.Contains(p.DeviceId)).ToList();
            // Legacy imports can reference products by ETS ID alone.
            var missing = participants.Where(p => p.ProductId == null && p.ProductRefId != null).ToArray();
            var projects = missing.Select(p => p.ProjectId).Distinct().ToArray();
            var references = missing.Select(p => p.ProductRefId).Distinct().ToArray();
            var legacy = missing.Length == 0 ? null : _dbContext.KnxProducts.AsNoTracking()
                .Where(p => projects.Contains(p.ProjectId) && references.Contains(p.ExternalId))
                .ToDictionary(p => (p.ProjectId, p.ExternalId));
            foreach (var group in participants.GroupBy(p => p.DeviceId))
            {
                var device = group.First().Device;
                var keys = group.Select(p =>
                {
                    var product = p.ProductId != null ? p.Product : legacy?.GetValueOrDefault((p.ProjectId, p.ProductRefId));
                    if (product == null || product.ProjectId != p.ProjectId) return null;
                    var owner = device.Manufacturer ?? directory.Find(product.ManufacturerName);
                    return ProductKey.Create(owner?.Name, product.OrderNumber);
                }).Distinct().ToArray();
                if (keys.Length != 1 || keys[0] is not { } key ||
                    directory.Find(key.ManufacturerName) is not { } manufacturer) continue;

                // A conflict stays unresolved even if either decision is repeated later.
                _dbContext.Database.ExecuteSql($"""
                    INSERT INTO PersonalProductRules (ManufacturerId, OrderNumber, Type)
                    VALUES ({manufacturer.Id}, {key.OrderNumber}, {changes[group.Key]})
                    ON CONFLICT (ManufacturerId, OrderNumber) DO UPDATE SET Type = NULL
                    WHERE PersonalProductRules.Type <> excluded.Type
                    """);
            }
        }

        public ProjectItem ChangeContainerType(Guid id, Type type)
        {
            using var transaction = _dbContext.Database.BeginTransaction();
            var items = _dbContext.ProjectItems.AsNoTracking();
            var item = items.Single(p => p.Id == id);
            var current = ContainerType(item);
            if (!ContainerTypes.Contains(type) || !GetContainerTypes(item).Contains(type))
                throw new InvalidOperationException("Invalid container type.");
            if (current == type) return item;

            // TPT stores the subtype separately. Keep the ProjectItems row and all references.
            if (current != typeof(ProjectItem))
            {
                var source = _dbContext.Model.FindEntityType(current).GetTableName();
                var delete = $"DELETE FROM \"{source}\" WHERE Id = {{0}}";
                if (_dbContext.Database.ExecuteSqlRaw(delete, id) != 1)
                    throw new DbUpdateConcurrencyException();
            }
            var destination = _dbContext.Model.FindEntityType(type).GetTableName();
            var insert = $"INSERT INTO \"{destination}\" (Id) VALUES ({{0}})";
            _dbContext.Database.ExecuteSqlRaw(insert, id);
            var updated = items.Single(p => p.Id == id);
            transaction.Commit();
            return updated;
        }

        public override async Task DeleteAsync(ProjectItem entity)
        {
            // The displayed tree excludes inactive ETS items. Include them in the same write.
            var ids = await _dbContext.Database.SqlQuery<Guid>($"""
                WITH RECURSIVE branch(Id) AS (
                    SELECT Id FROM ProjectItems WHERE Id = {entity.Id} AND ProjectId = {entity.ProjectId}
                    UNION
                    SELECT child.Id FROM ProjectItems child JOIN branch ON child.ParentId = branch.Id
                    WHERE child.ProjectId = {entity.ProjectId}
                )
                SELECT Id FROM branch
                """).ToListAsync();
            if (ids.Count == 0) throw new DbUpdateConcurrencyException("Project item no longer exists.");

            var items = await _dbContext.ProjectItems.AsTracking().Where(x => ids.Contains(x.Id)).ToListAsync();
            var functions = await _dbContext.BuildingFunctions.AsTracking()
                .Where(x => x.LocationId.HasValue && ids.Contains(x.LocationId.Value)).ToListAsync();
            _dbContext.RemoveRange(functions);

            _dbContext.RemoveRange(items);
            await SaveAndDetachAsync();
        }

        public async Task<bool> DeleteFunctionAsync(Guid locationId, Guid functionId) =>
            await _dbContext.BuildingFunctions
                .Where(f => f.Id == functionId && f.LocationId == locationId && !f.EtsInactive)
                .ExecuteDeleteAsync() == 1;

        private sealed record LocatedFunction(Guid LocationId, StructureFunction Function);

        private IQueryable<LocatedFunction> ActiveFunctions(Guid? projectId, Guid? locationId) =>
            _dbContext.BuildingFunctions
                .Where(f => !f.EtsInactive && f.LocationId.HasValue
                    && (projectId == null || f.ProjectId == projectId)
                    && (locationId == null || f.LocationId == locationId))
                .OrderBy(f => f.Name).ThenBy(f => f.Id)
                .Select(f => new LocatedFunction(f.LocationId.Value, new StructureFunction(f.Name,
                    f.FunctionType == null ? null : f.FunctionType.Name ?? f.FunctionType.ExternalId,
                    f.Id, BuildingFunction.ResolveType(f.Kind, f.FunctionType.ExternalId), f.InstallationId, f.Description)));

        public IReadOnlyList<KnxInstallation> GetInstallations(Guid locationId) =>
            _dbContext.KnxInstallations.AsNoTracking().Where(i => _dbContext.ProjectItems
                .Any(p => p.Id == locationId && p.ProjectId == i.ProjectId)).OrderBy(i => i.Name).ToList();

        public async Task SaveFunctionAsync(Guid locationId, Guid installationId, Guid? id, string name,
            StandardFunctionType type, string description = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var externalId = BuildingFunction.EtsTypeId(type);
            var installation = GetInstallations(locationId).Single(i => i.Id == installationId);
            var function = id.HasValue
                ? await _dbContext.BuildingFunctions.AsTracking().Include(f => f.FunctionType)
                    .SingleAsync(f => f.Id == id && f.LocationId == locationId &&
                        f.InstallationId == installationId && !f.EtsInactive)
                : new BuildingFunction { ProjectId = installation.ProjectId, InstallationId = installationId,
                    LocationId = locationId, Status = FunctionStatus.Draft };

            // A rename must preserve unknown or deprecated ETS references.
            if (!id.HasValue || BuildingFunction.ResolveType(function.Kind, function.FunctionType?.ExternalId) != type)
            {
                var definition = await _dbContext.Set<KnxFunctionType>().AsTracking()
                    .SingleOrDefaultAsync(t => t.InstallationId == installationId && t.ExternalId == externalId);
                if (definition == null)
                {
                    definition = new KnxFunctionType { InstallationId = installationId, ExternalId = externalId };
                    _dbContext.Add(definition);
                }
                function.AssignType(definition);
            }
            function.Name = name.Trim();
            if (description != null)
                function.Description = string.IsNullOrWhiteSpace(description) ? null : description;
            if (!id.HasValue) _dbContext.Add(function);
            await SaveAndDetachAsync();
        }

        public async Task<ILookup<Guid, StructureFunction>> GetProjectFunctionsAsync(Guid projectId) =>
            (await ActiveFunctions(projectId, null).ToListAsync()).ToLookup(f => f.LocationId, f => f.Function);

        public IReadOnlyList<StructureFunction> GetFunctions(Guid locationId) =>
            ActiveFunctions(null, locationId).AsEnumerable().Select(f => f.Function).ToList();

        /// <summary>Gets the project items tree for a project asynchronous.</summary>
        /// <param name="projectId">The project identifier.</param>
        /// <param name="includeDevices">if set to <c>true</c> [include devices].</param>
        /// <returns>Returns the project items tree.</returns>
        public async Task<List<ProjectItem>> GetProjectItemTreeAsync(Guid projectId, bool includeDevices)
        {
            IQueryable<ProjectItem> query = _dbContext.ProjectItems.AsNoTracking()
                .Where(item => !item.EtsInactive);
            if (!includeDevices)
                query = query.Where(item => !(item is Device));
            else
                query = query.Include(item => ((Device)item).Manufacturer)
                    .Include(item => ((Device)item).KnxParticipants)
                    .ThenInclude(participant => participant.Line).ThenInclude(line => line.Area)
                    .Include(item => ((Device)item).KnxParticipants)
                    .ThenInclude(participant => participant.Product);

            var applications = includeDevices
                ? await _dbContext.KnxApplications.Where(a => a.ProjectId == projectId)
                    .Select(a => new { a.ExternalId, a.Name }).ToDictionaryAsync(a => a.ExternalId, a => a.Name)
                : null;
            var roots = await query.Where(item => item.ProjectId == projectId && item.ParentId == null)
                .ToListAsync();
            var level = roots;
            while (level.Count > 0)
            {
                if (applications != null)
                {
                    foreach (var device in level.OfType<Device>())
                    {
                        var names = device.KnxParticipants.SelectMany(p => p.ApplicationRefIds)
                            .Select(id => applications.GetValueOrDefault(id))
                            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct();
                        device.ApplicationName = string.Join(", ", names);
                    }
                }
                var ids = level.Select(item => item.Id).ToArray();
                var children = await query.Where(item => item.ParentId.HasValue && ids.Contains(item.ParentId.Value)
                    && (item.ProjectId == projectId || item.ProjectId == Guid.Empty)).ToListAsync();
                var byParent = children.ToLookup(item => item.ParentId);
                foreach (var item in level)
                {
                    // A proxy must not lazy-load a second copy into this explicitly assembled collection.
                    _dbContext.Entry(item).Collection(x => x.Children).IsLoaded = true;
                    item.Children = byParent[item.Id].ToList();
                }
                level = children;
            }
            return roots;
        }

        #endregion
    }
}
