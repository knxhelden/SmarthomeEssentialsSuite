using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using KnxHelden.SHES.Models.Entities.Knx;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Data.Repositories.ProjectItems
{
    public sealed record DeviceTypeUpdate(Guid Id, Models.Enumerations.DeviceType PreviousType,
        Models.Enumerations.DeviceTypeSource? PreviousSource, Models.Enumerations.DeviceType Type,
        Models.Enumerations.DeviceTypeSource Source, Models.Enumerations.DeviceTypeConfidence? Confidence);

    public interface IProjectItemRepository : IRepository<ProjectItem>
    {
        IReadOnlyList<Type> GetContainerTypes(ProjectItem item);
        IReadOnlyList<Manufacturer> GetManufacturers();
        void ChangeManufacturer(Guid id, Guid manufacturerId);
        void ChangeOrderNumber(Guid id, string orderNumber);
        void ChangeBusType(Guid id, Models.Enumerations.BusType type);
        void ChangeDeviceType(Guid id, Models.Enumerations.DeviceType type);
        void ApplyDeviceTypes(Guid projectId, IReadOnlyList<DeviceTypeUpdate> updates);
        ProjectItem ChangeContainerType(Guid id, Type type);
        Task<System.Linq.ILookup<Guid, StructureFunction>> GetProjectFunctionsAsync(Guid projectId);
        IReadOnlyList<StructureFunction> GetFunctions(Guid locationId);
        Task<bool> DeleteFunctionAsync(Guid locationId, Guid functionId);
        IReadOnlyList<KnxInstallation> GetInstallations(Guid locationId);
        Task SaveFunctionAsync(Guid locationId, Guid installationId, Guid? id, string name,
            StandardFunctionType type, string description = null);

        /// <summary>Gets the project items tree for a project asynchronous.</summary>
        /// <param name="projectId">The project identifier.</param>
        /// <param name="includeDevices">if set to <c>true</c> [include devices].</param>
        /// <returns>Returns the project items tree.</returns>
        Task<List<ProjectItem>> GetProjectItemTreeAsync(Guid projectId, bool includeDevices);
    }
}
