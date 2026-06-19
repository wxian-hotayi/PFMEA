using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;

namespace Pfmea.Services.Models;

public sealed class ModelService : IModelService
{
    private readonly IModelRepository _repo;
    private readonly IPfmeaRepository _masterlistRepo;
    private readonly IExcelReader _reader;
    private readonly IExcelWriter _writer;
    private readonly PathContext _pathContext;
    private readonly IHistoryService? _history;
    private readonly MasterlistGateway _gateway;
    private readonly ModelPathResolver _modelPaths;

    private AppPaths Paths => _pathContext.Paths;

    public ModelService(
        IModelRepository repo,
        IPfmeaRepository masterlistRepo,
        IExcelReader reader,
        IExcelWriter writer,
        PathContext pathContext,
        IHistoryService? history = null)
    {
        _repo = repo;
        _masterlistRepo = masterlistRepo;
        _reader = reader;
        _writer = writer;
        _pathContext = pathContext;
        _history = history;
        // Built from existing deps (no ctor-signature change — the ctor is pinned by several tests). In the
        // legacy layout the gateway delegates straight to masterlistRepo, so behaviour is unchanged; once the
        // merged layout exists it serves the per-customer projection of the global store.
        _gateway = new MasterlistGateway(new PpapStorageMode(pathContext), masterlistRepo, new MergedMasterlistStore(pathContext));
        _modelPaths = new ModelPathResolver(pathContext); // legacy paths in the legacy layout -> behaviour unchanged
    }

    /// <summary>The customer's Masterlist (validation/derivation source of truth), or null when none exists
    /// / fails to load. Routed through <see cref="MasterlistGateway"/>: legacy = the per-customer JSON;
    /// merged = the per-customer projection of the global store (Codes unique within the customer again).</summary>
    private PfmeaMasterList? TryLoadMasterlist(string customer)
    {
        if (!_gateway.Exists(customer)) return null;
        var res = _gateway.LoadForCustomer(customer);
        return res.IsSuccess ? res.Value : null;
    }

    /// <summary>
    /// Resolves the Masterlist xlsx (the template used to regenerate model deliverables). Merged layout: the
    /// single global Master_list.xlsx. Legacy layout: the linked workbook recorded in the Masterlist
    /// metadata, falling back to the newest xlsx in the customer's Masterlist folder. Empty if none found.
    /// </summary>
    private string ResolveMasterlistXlsx(string customer, PfmeaMasterList masterlist)
    {
        if (_gateway.IsMigrated)
            // G3: the per-customer 35-col workbooks no longer exist. Derive the 35-col model template from the
            // single authoritative merged workbook (Master_list/Master_excel/Masterlist.xlsx). The model
            // deliverable stays single-customer 35-col; ModelTemplateBuilder drops the merged Remark column.
            return ModelTemplateBuilder.FromMergedMaster(_pathContext.Ppap);

        var rel = masterlist.Metadata.LinkedXlsxRelativePath;
        if (!string.IsNullOrWhiteSpace(rel))
        {
            var path = Paths.ResolveXlsx(customer, rel);
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;
        }
        return Paths.FindLinkedXlsx(customer) ?? string.Empty;
    }

    public ModelSyncStatus CheckModelSync(string customer, string modelName, PfmeaMasterList? masterlist)
    {
        var load = _repo.Load(customer, modelName);
        if (!load.IsSuccess || load.Value == null)
            return ModelSyncStatus.Valid(modelName, SyncState.NoXlsx, 0);
        var modelJson = load.Value;

        var xlsx = _modelPaths.ModelXlsxPath(customer, modelName);
        if (!File.Exists(xlsx))
            return ModelSyncStatus.Valid(modelName, SyncState.NoXlsx, 0);

        var readRes = _reader.Read(xlsx, customer);
        if (!readRes.IsSuccess || readRes.Value == null)
            return ModelSyncStatus.Invalid(modelName,
                new[] { $"The model's Excel file could not be read: {readRes.ErrorMessage}" });
        var modelExcel = readRes.Value;

        // Structural validation against the Masterlist (source of truth) comes FIRST: an Excel that
        // contains process items/rows the Masterlist doesn't define is a validation failure, not drift,
        // and must never be treated as importable.
        var ml = masterlist ?? TryLoadMasterlist(customer);
        if (ml != null)
        {
            var errors = ModelValidator.Validate(modelExcel, ml);
            if (errors.Count > 0)
                return ModelSyncStatus.Invalid(modelName, errors);
        }

        if (modelJson.IsEmpty())
            return ModelSyncStatus.Valid(modelName, SyncState.Empty, 0);

        var diffs = SyncService.DiffMasterLists(modelJson, modelExcel);
        var state = diffs.Count == 0 ? SyncState.InSync : SyncState.Drifted;
        return ModelSyncStatus.Valid(modelName, state, diffs.Count);
    }

    public IReadOnlyList<ModelSummary> ListModels(string customer) => _repo.List(customer);

    public bool ModelExists(string customer, string modelName) => _repo.Exists(customer, modelName);

    public Result<PfmeaMasterList> LoadModel(string customer, string modelName) =>
        _repo.Load(customer, modelName);

    public Result SaveModel(string customer, string modelName, string masterlistXlsxPath,
        PfmeaMasterList model, AuditContext? audit = null)
    {
        var now = DateTimeOffset.UtcNow;
        if (model.Metadata.CreatedAt == default) model.Metadata.CreatedAt = now;
        model.Metadata.LastModifiedAt = now;

        // 1) JSON is the source of truth — commit it first.
        var saveJson = _repo.Save(customer, modelName, model);
        if (!saveJson.IsSuccess) return saveJson;

        // 2) Generate the Excel by copying the Masterlist template, then filling in the model rows.
        if (string.IsNullOrWhiteSpace(masterlistXlsxPath) || !File.Exists(masterlistXlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound,
                "Model JSON saved, but the Masterlist Excel template was not found, so the model Excel was not generated.");

        var modelXlsx = _modelPaths.ModelXlsxPath(customer, modelName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(modelXlsx)!);
            FileRetry.Do(() => File.Copy(masterlistXlsxPath, modelXlsx, overwrite: true));
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Model JSON saved, but copying the Excel template failed: {ex.Message}");
        }

        var writeRes = _writer.Write(model, modelXlsx);

        // 3) On a fully successful save, snapshot a revision (always) and append an audit entry (only
        //    when the caller described the action). Propagation passes audit=null → revision only.
        if (writeRes.IsSuccess && _history != null)
        {
            var rev = _history.RecordModelRevision(customer, modelName);
            if (audit != null)
                _history.AppendModelAudit(customer, new AuditEntry(
                    now, Environment.UserName, audit.Action, audit.Target, audit.Details,
                    audit.AffectedModels ?? Array.Empty<string>(), rev));
        }

        return writeRes;
    }

    public Result DeleteModel(string customer, string modelName)
    {
        var now = DateTimeOffset.UtcNow;
        var del = _repo.Delete(customer, modelName);
        try
        {
            var xlsx = _modelPaths.ModelXlsxPath(customer, modelName);
            if (File.Exists(xlsx)) File.Delete(xlsx);
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Model JSON removed, but deleting the Excel failed: {ex.Message}");
        }

        // No new revision (nothing to snapshot post-delete); the model's rev_hist is left as history.
        if (del.IsSuccess && _history != null)
            _history.AppendModelAudit(customer, new AuditEntry(
                now, Environment.UserName, "Delete Model", modelName, "Model deleted",
                Array.Empty<string>(), 0));

        // Remove the model's entire folder (json, rev_hist, any lock file) so a deleted model leaves
        // nothing behind. The "Delete Model" audit entry lives in the shared doctype-level audit_log,
        // outside the folder, so the deletion still leaves a trail. The delete is robust (clears read-only
        // attributes and retries to ride out the brief Windows handle-release race); if the folder still
        // cannot be removed, surface it instead of silently leaving the folder behind.
        var folder = _modelPaths.ModelFolder(customer, modelName);
        if (!TryDeleteDirectory(folder))
            return Result.Fail(ErrorCode.WriteFailed,
                "The model was removed, but its folder could not be fully deleted — a file inside may be " +
                $"open or locked (for example the model's Excel, or a lock file). Close it and try again.\n\n{folder}");

        return del;
    }

    /// <summary>
    /// Deletes a directory tree robustly: clears read-only attributes, then retries a few times to ride
    /// out the brief Windows window where a just-released handle (a file we deleted, an antivirus/indexer
    /// scan, or an Excel <c>~$</c> ghost) still blocks <see cref="Directory.Delete(string, bool)"/>.
    /// Returns true once the directory no longer exists.
    /// </summary>
    private static bool TryDeleteDirectory(string dir)
    {
        if (!Directory.Exists(dir)) return true;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        if (fi.IsReadOnly) fi.IsReadOnly = false;
                    }
                    catch { /* one odd file shouldn't abort the sweep */ }
                }
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { /* in use / "directory not empty" race — retry */ }
            catch (UnauthorizedAccessException) { /* read-only / ACL race — retry */ }

            if (!Directory.Exists(dir)) return true;
            Thread.Sleep(80); // let the blocking handle release, then try again
        }

        return !Directory.Exists(dir);
    }

    public bool IsModelXlsxLocked(string customer, string modelName) =>
        _writer.IsLocked(_modelPaths.ModelXlsxPath(customer, modelName));

    public IReadOnlyList<OrphanXlsxInfo> FindUnlinkedXlsx(string customer) =>
        _repo.ListUnlinkedXlsx(customer)
            .Select(path => new OrphanXlsxInfo(
                Path.GetFileNameWithoutExtension(path), path, _reader.IsPfmeaWorkbook(path)))
            .ToList();

    /// <summary>
    /// Rebuilds a model from the Masterlist using a manually-created or JSON-missing Excel. The Excel
    /// is read ONLY to learn which process items (by Code) the model is about; everything else (rows,
    /// order, descriptions, cover) is rebuilt from the Masterlist. Writes the JSON and regenerates the
    /// model's xlsx from the Masterlist template, overwriting the manual file (no backup is kept).
    /// </summary>
    public Result ImportFromXlsx(string customer, string xlsxPath)
    {
        if (!File.Exists(xlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound, $"File not found: {xlsxPath}");

        var name = Path.GetFileNameWithoutExtension(xlsxPath);
        if (string.IsNullOrWhiteSpace(name))
            return Result.Fail(ErrorCode.WriteFailed, "Could not derive a model name from the file.");

        // Never clobber an existing model. The real rebuild callers (orphan auto-import, MissingData
        // rebuild) only ever target a name with no JSON on disk, so this guard never blocks a legitimate
        // rebuild — it only protects against an accidental name collision.
        if (_repo.Exists(customer, name))
            return Result.Fail(ErrorCode.WriteFailed, $"A model named '{name}' already exists.");

        // The Masterlist is the only source of truth — required to rebuild.
        var masterlist = TryLoadMasterlist(customer);
        if (masterlist == null)
            return Result.Fail(ErrorCode.ValidationFailed,
                "Cannot rebuild the model: the customer's Masterlist could not be loaded.");

        // Read the Excel ONLY to discover which process items (by Code) the model references.
        var readRes = _reader.Read(xlsxPath, customer);
        if (!readRes.IsSuccess || readRes.Value == null)
            return Result.Fail(readRes.ErrorCode, readRes.ErrorMessage ?? "Could not read the workbook.");
        var fromXlsx = readRes.Value;

        // Rebuildable only if every referenced Code exists in the Masterlist.
        var errors = ModelValidator.Validate(fromXlsx, masterlist);
        if (errors.Count > 0)
            return Result.Fail(ErrorCode.ValidationFailed, BuildValidationMessage(errors));

        // Build a fresh model entirely from the Masterlist (General rows in, Special out, cover template).
        var model = ModelRebuilder.Rebuild(fromXlsx, masterlist, customer);

        // Seed sensible dates from the file so the listed model shows real timestamps.
        try
        {
            model.Metadata.CreatedAt = File.GetCreationTimeUtc(xlsxPath);
            model.Metadata.LastModifiedAt = File.GetLastWriteTimeUtc(xlsxPath);
        }
        catch { /* keep defaults if the filesystem calls fail */ }

        // Regenerate the deliverable from the Masterlist template so JSON and Excel agree.
        var templatePath = ResolveMasterlistXlsx(customer, masterlist);
        if (string.IsNullOrWhiteSpace(templatePath) || !File.Exists(templatePath))
            return Result.Fail(ErrorCode.XlsxNotFound,
                "Cannot rebuild the model Excel: the Masterlist Excel template was not found.");

        var save = SaveModel(customer, name, templatePath, model,
            new AuditContext("Rebuild Model", name, "Rebuilt from Masterlist"));

        // Final-state guarantee: the only xlsx for the model is now Model List/{name}/{name}.xlsx.
        // If the source was a loose file elsewhere (e.g. directly under Model List/), remove it so it
        // does not re-surface as an orphan on the next scan.
        if (save.IsSuccess)
        {
            var target = _modelPaths.ModelXlsxPath(customer, name);
            if (!string.Equals(Path.GetFullPath(xlsxPath), Path.GetFullPath(target),
                    StringComparison.OrdinalIgnoreCase))
            {
                try { if (File.Exists(xlsxPath)) File.Delete(xlsxPath); } catch { /* best effort */ }
            }
        }

        return save;
    }

    public IReadOnlyList<string> FindModelsUsingProcessItem(string customer, string sheetKey, string processItemCode)
    {
        var hits = new List<string>();
        foreach (var summary in _repo.List(customer))
        {
            var load = _repo.Load(customer, summary.Name);
            if (!load.IsSuccess || load.Value == null) continue;
            if (!load.Value.Sheets.TryGetValue(sheetKey, out var sheet)) continue;
            if (sheet.ProcessItems.Any(p => string.Equals(p.Code, processItemCode, StringComparison.OrdinalIgnoreCase)))
                hits.Add(summary.Name);
        }
        return hits;
    }

    public ModelSyncSummary PropagateProcessItem(string customer, string sheetKey, ProcessItem masterItem, string masterlistXlsxPath)
    {
        int updated = 0;
        var failures = new List<string>();

        // Load each model once (previously this scanned all models via FindModelsUsingProcessItem, then
        // re-loaded each hit). The filter below — load-success, sheet present, code present — matches
        // FindModelsUsingProcessItem exactly, so the same models are updated in the same (_repo.List) order.
        foreach (var summary in _repo.List(customer))
        {
            var load = _repo.Load(customer, summary.Name);
            if (!load.IsSuccess || load.Value == null) continue;

            var model = load.Value;
            if (!model.Sheets.TryGetValue(sheetKey, out var sheet)) continue;
            var modelItem = sheet.ProcessItems
                .FirstOrDefault(p => string.Equals(p.Code, masterItem.Code, StringComparison.OrdinalIgnoreCase));
            if (modelItem == null) continue;

            // Propagate the process-item identity fields, then reconcile rows least-destructively.
            modelItem.Name = masterItem.Name;
            modelItem.ExternalReference = masterItem.ExternalReference;
            modelItem.Rows = ModelReconciler.Reconcile(modelItem, masterItem);

            var save = SaveModel(customer, summary.Name, masterlistXlsxPath, model);
            if (save.IsSuccess) updated++;
            else failures.Add($"{summary.Name}: {save.ErrorMessage}");
        }

        return new ModelSyncSummary(updated, failures);
    }

    public ModelSyncSummary RemoveProcessItemFromModels(string customer, string sheetKey, string processItemCode, string masterlistXlsxPath)
    {
        int updated = 0;
        var failures = new List<string>();

        // Load each model once and only act on those that use the item (same filter/order as before).
        foreach (var summary in _repo.List(customer))
        {
            var load = _repo.Load(customer, summary.Name);
            if (!load.IsSuccess || load.Value == null) continue;

            var model = load.Value;
            if (!model.Sheets.TryGetValue(sheetKey, out var sheet)) continue;
            if (!sheet.ProcessItems.Any(p => string.Equals(p.Code, processItemCode, StringComparison.OrdinalIgnoreCase)))
                continue;

            sheet.ProcessItems.RemoveAll(p => string.Equals(p.Code, processItemCode, StringComparison.OrdinalIgnoreCase));

            var save = SaveModel(customer, summary.Name, masterlistXlsxPath, model);
            if (save.IsSuccess) updated++;
            else failures.Add($"{summary.Name}: {save.ErrorMessage}");
        }

        return new ModelSyncSummary(updated, failures);
    }

    /// <summary>
    /// Builds a one-file sync report for a model (its JSON vs its Excel), for the per-model reconcile
    /// dialog. Assumes the model passed structural validation (callers use <see cref="CheckModelSync"/>
    /// to decide between reconcile vs. validation-failure handling).
    /// </summary>
    public Result<SyncReport> BuildModelSyncReport(string customer, string modelName)
    {
        var load = _repo.Load(customer, modelName);
        if (!load.IsSuccess || load.Value == null)
            return Result<SyncReport>.Fail(load.ErrorCode, load.ErrorMessage ?? "Model not found");
        var modelJson = load.Value;

        var xlsx = _modelPaths.ModelXlsxPath(customer, modelName);
        var rel = $"{modelName}.xlsx";
        if (!File.Exists(xlsx))
            return Result<SyncReport>.Ok(new SyncReport(modelName, SyncState.NoXlsx, Array.Empty<FileDiff>()));

        var readRes = _reader.Read(xlsx, customer);
        if (!readRes.IsSuccess || readRes.Value == null)
            return Result<SyncReport>.Fail(readRes.ErrorCode, readRes.ErrorMessage ?? "Could not read the model Excel");

        var diffs = SyncService.DiffMasterLists(modelJson, readRes.Value);
        var state = modelJson.IsEmpty()
            ? SyncState.Empty
            : (diffs.Count == 0 ? SyncState.InSync : SyncState.Drifted);
        var report = new SyncReport(modelName, state, new[] { new FileDiff(rel, diffs) });
        return Result<SyncReport>.Ok(report);
    }

    /// <summary>
    /// Reconciles a model's Excel against its trusted JSON. Because the Excel is never a source of
    /// truth for a model, the only non-skip action restores the Excel from the saved JSON (discarding
    /// any manual Excel edits). <c>Skip</c> does nothing. (A full Masterlist rebuild is handled by
    /// <see cref="ImportFromXlsx"/> when no trusted JSON exists.)
    /// </summary>
    public Result ApplyModelSync(string customer, string modelName, SyncDirection direction)
    {
        if (direction == SyncDirection.Skip) return Result.Ok();

        var xlsx = _modelPaths.ModelXlsxPath(customer, modelName);

        // UseJson (and any non-skip direction): regenerate the Excel from the saved model JSON.
        var load = _repo.Load(customer, modelName);
        if (!load.IsSuccess || load.Value == null)
            return Result.Fail(load.ErrorCode, load.ErrorMessage ?? "Model not found");
        if (!File.Exists(xlsx))
            return Result.Fail(ErrorCode.XlsxNotFound, $"The model Excel '{modelName}.xlsx' is missing.");
        return _writer.Write(load.Value, xlsx);
    }

    /// <summary>
    /// Reconciles manually-added Excel files (xlsx with no model JSON). NOTHING is auto-created — every
    /// outcome is surfaced for the user to act on:
    /// <list type="bullet">
    /// <item>A file whose name is in <paramref name="knownModelNames"/> is a model the app was already
    /// showing whose JSON has been deleted — reported as <see cref="OrphanReconcileResult.MissingData"/>
    /// and NOT rebuilt (so the deletion stays visible).</item>
    /// <item>A valid PFMEA workbook with no JSON is reported as <see cref="OrphanReconcileResult.Importable"/>
    /// — the user is told it can be built from the Masterlist, but the JSON is NOT auto-created.</item>
    /// <item>Anything else (not a PFMEA workbook) is reported as
    /// <see cref="OrphanReconcileResult.NotImportable"/> with a reason.</item>
    /// </list>
    /// Idempotent — the classification is the same on every pass until the user acts.
    /// </summary>
    public OrphanReconcileResult SyncOrphans(string customer, IReadOnlySet<string> knownModelNames)
    {
        var notImportable = new List<OrphanIssue>();
        var missingData = new List<string>();
        var importable = new List<string>();

        foreach (var orphan in FindUnlinkedXlsx(customer))
        {
            // A model we were already showing lost its JSON -> flag it, do NOT silently rebuild.
            if (knownModelNames.Contains(orphan.Name))
            {
                missingData.Add(orphan.Name);
                continue;
            }

            if (!orphan.IsImportable)
            {
                notImportable.Add(new OrphanIssue(orphan.Name,
                    "Not a PFMEA workbook (missing the SMT / BE / Shipping sheets)."));
                continue;
            }

            // A valid PFMEA workbook with no JSON: do NOT auto-create the JSON. Surface it as
            // "Importable" so the user explicitly chooses to build it from the Masterlist.
            importable.Add(orphan.Name);
        }

        return new OrphanReconcileResult(notImportable, missingData, importable);
    }

    /// <summary>Formats validation errors into the detailed summary shown to the user.</summary>
    public static string BuildValidationMessage(IReadOnlyList<string> errors) =>
        "Import validation failed:\n\n - " + string.Join("\n - ", errors) +
        "\n\nPlease update the Masterlist or remove the invalid entries before importing.";

}
