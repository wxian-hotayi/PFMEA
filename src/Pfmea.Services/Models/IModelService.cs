using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;

namespace Pfmea.Services.Models;

/// <summary>
/// Orchestrates model persistence: JSON (source of truth) plus a generated Excel file produced by
/// copying the customer's Masterlist xlsx as a template. The only place that writes model files.
/// </summary>
public interface IModelService
{
    IReadOnlyList<ModelSummary> ListModels(string customer);
    bool ModelExists(string customer, string modelName);
    Result<PfmeaMasterList> LoadModel(string customer, string modelName);

    /// <summary>
    /// Writes the model JSON and generates {name}.xlsx by copying the Masterlist template then filling
    /// in the model rows. On success records a model revision snapshot; when <paramref name="audit"/>
    /// is supplied, also appends a models-audit entry (propagation passes null → revision only).
    /// </summary>
    Result SaveModel(string customer, string modelName, string masterlistXlsxPath,
        PfmeaMasterList model, AuditContext? audit = null);

    /// <summary>Deletes the model JSON, its backups, and the generated xlsx.</summary>
    Result DeleteModel(string customer, string modelName);

    /// <summary>True when the model's generated xlsx exists but is locked (open in Excel).</summary>
    bool IsModelXlsxLocked(string customer, string modelName);

    /// <summary>
    /// Computes one model's sync standing: validates its Excel against the Masterlist (source of
    /// truth) and, if it passes, compares the model JSON to its Excel for value drift. Pass the
    /// already-loaded <paramref name="masterlist"/> to avoid reloading it per model when checking many;
    /// pass null to have it loaded on demand.
    /// </summary>
    ModelSyncStatus CheckModelSync(string customer, string modelName, PfmeaMasterList? masterlist);

    /// <summary>Builds a one-file sync report (model JSON vs its Excel) for the per-model reconcile dialog.</summary>
    Result<SyncReport> BuildModelSyncReport(string customer, string modelName);

    /// <summary>
    /// Reconciles a model: Use Excel imports the Excel into the model JSON (validated first), Use JSON
    /// rewrites the Excel from the saved JSON, Skip does nothing.
    /// </summary>
    Result ApplyModelSync(string customer, string modelName, SyncDirection direction);

    /// <summary>
    /// Finds model-folder xlsx files with no sibling JSON, each flagged with whether it is an
    /// importable PFMEA workbook. Lets the UI offer to import the valid ones and back up the rest.
    /// </summary>
    IReadOnlyList<OrphanXlsxInfo> FindUnlinkedXlsx(string customer);

    /// <summary>
    /// Imports an unlinked xlsx as a model by generating its sibling JSON (model name = file name);
    /// the existing xlsx is kept as the model's deliverable. Fails if the name is already taken or
    /// the workbook cannot be read.
    /// </summary>
    Result ImportFromXlsx(string customer, string xlsxPath);

    /// <summary>
    /// Reconciles unlinked Excel files WITHOUT auto-creating any JSON: valid PFMEA workbooks with no
    /// JSON are returned as <c>Importable</c> (the user explicitly builds them), non-PFMEA files as
    /// <c>NotImportable</c>, and files whose name is in <paramref name="knownModelNames"/> (a model the
    /// app was already showing whose JSON went missing) as <c>MissingData</c> — none are rebuilt here.
    /// </summary>
    OrphanReconcileResult SyncOrphans(string customer, IReadOnlySet<string> knownModelNames);

    /// <summary>Names of existing models whose given sheet contains a process item with the given Code.</summary>
    IReadOnlyList<string> FindModelsUsingProcessItem(string customer, string sheetKey, string processItemCode);

    /// <summary>
    /// Reconciles every model that uses <paramref name="masterItem"/> (matched by Code in
    /// <paramref name="sheetKey"/>) against the Masterlist's latest version (least-destructive merge via
    /// <see cref="ModelReconciler"/>), then saves each model's JSON and regenerates its xlsx.
    /// </summary>
    ModelSyncSummary PropagateProcessItem(string customer, string sheetKey, ProcessItem masterItem, string masterlistXlsxPath);

    /// <summary>Removes the process item with the given Code from every model that uses it, then regenerates each.</summary>
    ModelSyncSummary RemoveProcessItemFromModels(string customer, string sheetKey, string processItemCode, string masterlistXlsxPath);
}
