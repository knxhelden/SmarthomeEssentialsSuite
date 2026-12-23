using System;
using KnxHelden.SHES.Models.Observables;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed record DeviceTypePreparation(Guid ProjectId, string ProjectName, StructureSelection? Selection)
{
    public static DeviceTypePreparation? Create(ObservableProject? project, StructureSelection selection)
    {
        if (project == null) return null;
        var belongsToProject = selection.Location?.entity.ProjectId == project.Id;
        return new(project.Id, project.Name, belongsToProject ? selection : null);
    }
}
