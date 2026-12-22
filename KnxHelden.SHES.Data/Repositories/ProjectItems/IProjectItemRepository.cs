using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Observables;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Data.Repositories.ProjectItems
{
    public interface IProjectItemRepository : IRepository<ProjectItem>
    {
        IReadOnlyList<StructureFunction> GetFunctions(Guid locationId);

        /// <summary>Gets the project items tree for a project asynchronous.</summary>
        /// <param name="projectId">The project identifier.</param>
        /// <param name="includeDevices">if set to <c>true</c> [include devices].</param>
        /// <returns>Returns the project items tree.</returns>
        Task<List<ProjectItem>> GetProjectItemTreeAsync(Guid projectId, bool includeDevices);
    }
}