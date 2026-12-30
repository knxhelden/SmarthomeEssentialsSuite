using KnxHelden.SHES.Data;
using KnxHelden.SHES.Data.Repositories.Manufacturers;
using KnxHelden.SHES.Data.Repositories.Projects;
using KnxHelden.SHES.Knx;
using KnxHelden.SHES.Models.Observables;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.ApplicationModel.Resources;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace KnxHelden.SHES.Services.Knx;

public sealed class KnxImportService(ResourceLoader resources, ILogger<KnxImportService> logger,
    IProjectRepository projects, IManufacturerRepository manufacturers, EtsProjectReader reader, ShesDbContext db)
    : ServiceBase(resources, logger), IKnxImportService
{
    public Task<bool> ProtectionCheckAsync(string path) => reader.IsProtectedAsync(path);

    public async Task<KnxImportResult> ImportProjectAsync(string path, KnxImportOptions options, string password = "", System.IProgress<int> progress = null)
    {
        try
        {
            if (!KnxImportOptions.IsValidNumber(options.ProjectNumber)) return Error("Failed");
            var selection = new EtsImportOptions(options.ImportStructure, options.ImportDevices) { Progress = progress };
            var file = await EtsFile.ReadAsync(path, password, selection);
            var source = file.Project;
            progress?.Report(70);
            if (await Task.Run(() => projects.ExistsAsync(source.Name)))
                return Error("AlreadyExists");

            var existing = await Task.Run(() => manufacturers.GetAllAsync());
            progress?.Report(75);
            var warnings = source.Warnings.ToList();
            var mappings = new System.Collections.Generic.List<EtsImportMapping>();
            var project = await Task.Run(() => KnxProjectMapper.Map(source, existing, warnings, mappings));
            project.Number = options.ProjectNumber.Trim();
            source = source with { Warnings = warnings };
            file = file with { Project = source };
            var data = new KnxImportData
            {
                Project = new ObservableProject(project),
                Warnings = source.Warnings,
                Source = source,
                Products = source.Products.Select(p => new KnxProduct
                {
                    Id = p.Id, Name = p.Name, OrderNumber = p.OrderNumber
                }).ToList()
            };
            progress?.Report(90);
            await Task.Run(async () =>
            {
                KnxRevision.RecordInitial(db, project, file, options.ImportDevices && options.ImportStructure, mappings);
                await projects.CreateAsync(project);
            });
            return new KnxImportResult { Data = data };
        }
        catch (EtsImportException ex)
        {
            return Error(ex.Error.ToString());
        }
        catch (Exception ex)
        {
            // Do not log project contents, paths or supplied passwords.
            _logger.LogError("ETS import failed ({ErrorType}).", ex.GetType().Name);
            return Error("Failed");
        }
    }

    private KnxImportResult Error(string key) => new()
    {
        Successful = false,
        ErrorMessage = _resourceLoader.GetString("KnxImport_" + key)
    };
}
