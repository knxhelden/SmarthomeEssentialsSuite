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
    IProjectRepository projects, IManufacturerRepository manufacturers, EtsProjectReader reader)
    : ServiceBase(resources, logger), IKnxImportService
{
    public Task<bool> ProtectionCheckAsync(string path) => reader.IsProtectedAsync(path);

    public async Task<KnxImportResult> ImportProjectAsync(string path, KnxImportOptions options, string password = "")
    {
        try
        {
            var selection = new EtsImportOptions(options.ImportStructure, options.ImportDevices);
            var source = await reader.ReadAsync(path, selection, password);
            if (await projects.ExistsAsync(source.Name))
                return Error("AlreadyExists");

            var existing = await manufacturers.GetAllAsync();
            var (project, analysis) = await Task.Run(() =>
                (KnxProjectMapper.Map(source, existing), KnxAnalyzer.Analyze(source)));
            var data = new KnxImportData
            {
                Project = new ObservableProject(project),
                Analysis = analysis,
                Warnings = source.Warnings,
                Source = source,
                Products = source.Products.Select(p => new KnxProduct
                {
                    Id = p.Id, Name = p.Name, OrderNumber = p.OrderNumber
                }).ToList()
            };
            await projects.CreateAsync(project);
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
