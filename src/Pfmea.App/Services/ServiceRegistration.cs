using Microsoft.Extensions.DependencyInjection;
using Pfmea.App.ViewModels;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Folder;
using Pfmea.Services.Models;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;

namespace Pfmea.App.Services;

public static class ServiceRegistration
{
    public static IServiceCollection AddPfmeaApp(this IServiceCollection services)
    {
        services.AddSingleton<PathContext>();
        services.AddSingleton(_ => UserSettings.Load());

        services.AddSingleton<IEditLockService, EditLockService>();
        services.AddSingleton<ICustomerFolderScanner, CustomerFolderScanner>();
        services.AddSingleton<IExcelReader, ClosedXmlExcelReader>();
        services.AddSingleton<IExcelWriter, ClosedXmlExcelWriter>();
        services.AddSingleton<IExcelMasterlistReader, ExcelMasterlistReader>();
        services.AddSingleton<IPfmeaRepository, JsonPfmeaRepository>();
        services.AddSingleton<IModelRepository, ModelRepository>();
        services.AddSingleton<IModelService, ModelService>();
        services.AddSingleton<RevisionStore>();
        services.AddSingleton<AuditLog>();
        services.AddSingleton<IHistoryService, HistoryService>();
        services.AddSingleton<ISyncService, SyncService>();

        // Phase G (PPAP-centered merged storage). Registered but INERT: nothing injects the gateway/migrator
        // into the live flow yet, and PpapStorageMode stays Legacy until Masterlist.json exists (the merged
        // store activates once that single file is present; no .storage_version sentinel is used).
        services.AddSingleton<MergedMasterlistStore>();
        services.AddSingleton<PpapStorageMode>();
        services.AddSingleton<MasterlistGateway>();
        services.AddSingleton<StorageMigrationV3>();

        services.AddSingleton<MainViewModel>();

        return services;
    }
}
