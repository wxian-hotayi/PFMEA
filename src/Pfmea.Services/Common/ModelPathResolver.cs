namespace Pfmea.Services.Common;

/// <summary>
/// Mode-aware resolver for per-customer MODEL paths. Models stay per-customer in both layouts, but the
/// folder scheme differs: legacy <c>{customer}/Models/PFMEA/Model List/{name}/</c> vs migrated
/// <c>Models/{customer}/{name}/</c>. Switches on <see cref="PpapStorageMode"/> so model storage, locks,
/// revisions and audit land in the right place before vs after migration. In the legacy layout every
/// method returns exactly the legacy <see cref="AppPaths"/> path, so behaviour is unchanged until migration.
/// </summary>
public sealed class ModelPathResolver
{
    private readonly PathContext _pathContext;

    public ModelPathResolver(PathContext pathContext) => _pathContext = pathContext;

    private bool Migrated => new PpapStorageMode(_pathContext).IsMigrated;
    private AppPaths Legacy => _pathContext.Paths;
    private PPAPStoragePaths Merged => _pathContext.Ppap;

    /// <summary>True when serving the migrated layout.</summary>
    public bool IsMigrated => Migrated;

    /// <summary>The folder that holds the per-model subfolders for a customer.</summary>
    public string ModelsContainer(string customer) =>
        Migrated ? Merged.ModelsCustomerFolder(customer) : Legacy.ModelListFolder(customer);

    public string ModelFolder(string customer, string modelName) =>
        Migrated ? Merged.ModelFolder(customer, modelName) : Legacy.ModelFolder(customer, modelName);

    public string ModelJsonPath(string customer, string modelName) =>
        Migrated ? Merged.ModelJsonPath(customer, modelName) : Legacy.ModelJsonPath(customer, modelName);

    public string ModelXlsxPath(string customer, string modelName) =>
        Migrated ? Merged.ModelXlsxPath(customer, modelName) : Legacy.ModelXlsxPath(customer, modelName);

    public string ModelEditLockPath(string customer, string modelName) =>
        Migrated ? Merged.ModelEditLockPath(customer, modelName) : Legacy.ModelEditLockPath(customer, modelName);

    public string ModelRevHistFolder(string customer, string modelName) =>
        Migrated ? Merged.ModelRevHistFolder(customer, modelName) : Legacy.ModelRevHistFolder(customer, modelName);

    /// <summary>Per-customer models audit log (merged: <c>Models/{customer}/audit_log.json</c>;
    /// legacy: <c>{customer}/Models/PFMEA/audit_log.json</c>).</summary>
    public string ModelsAuditLogPath(string customer) =>
        Migrated ? Merged.ModelsCustomerAuditLogPath(customer) : Legacy.ModelsAuditLogPath(customer);
}
