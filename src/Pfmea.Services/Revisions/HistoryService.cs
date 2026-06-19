using System.Text.Json;
using System.Text.Json.Nodes;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;

namespace Pfmea.Services.Revisions;

public sealed class HistoryService : IHistoryService
{
    private readonly PathContext _pathContext;
    private readonly RevisionStore _revisions;
    private readonly AuditLog _audit;
    private readonly ModelPathResolver _modelPaths;
    private readonly MergedMasterlistStore _merged;

    private AppPaths Paths => _pathContext.Paths;
    private PPAPStoragePaths P => _pathContext.Ppap;
    private bool Migrated => new PpapStorageMode(_pathContext).IsMigrated;

    public HistoryService(PathContext pathContext, RevisionStore revisions, AuditLog audit)
    {
        _pathContext = pathContext;
        _revisions = revisions;
        _audit = audit;
        _modelPaths = new ModelPathResolver(pathContext); // legacy paths in the legacy layout -> behaviour unchanged
        _merged = new MergedMasterlistStore(pathContext);
    }

    public int RecordMasterlistRevision(string customer)
    {
        var live = Paths.PfmeaJsonPath(customer);
        if (!File.Exists(live)) return 0;
        return _revisions.WriteSnapshot(Paths.MasterlistRevHistFolder(customer), File.ReadAllText(live));
    }

    public void AppendMasterlistAudit(string customer, AuditEntry entry) =>
        TryAppendAudit(Paths.MasterlistAuditLogPath(customer), entry);

    public int RecordModelRevision(string customer, string modelName)
    {
        var live = _modelPaths.ModelJsonPath(customer, modelName);
        if (!File.Exists(live)) return 0;
        var folder = _modelPaths.ModelRevHistFolder(customer, modelName);
        var raw = File.ReadAllText(live);
        // Merged layout writes the wrapped 6-digit envelope; legacy writes the raw rev_NNN snapshot (the
        // format HistoryServiceTests pin). Either way the model's JSON is snapshotted as the revision data.
        if (Migrated)
            return _revisions.WriteWrapped(folder, new RevisionEnvelope
            {
                Timestamp = DateTimeOffset.UtcNow,
                User = Environment.UserName,
                Action = "save",
                Data = System.Text.Json.Nodes.JsonNode.Parse(raw)
            });
        return _revisions.WriteSnapshot(folder, raw);
    }

    public void AppendModelAudit(string customer, AuditEntry entry) =>
        TryAppendAudit(_modelPaths.ModelsAuditLogPath(customer), entry);

    /// <summary>Best-effort audit append: the data save/restore has ALREADY committed by the time we get here,
    /// so a present-but-locked/corrupt audit file (which <see cref="AuditLog.ReadStrict"/> refuses to overwrite,
    /// throwing rather than wiping) must NOT turn the committed operation into a crash. The audit entry is
    /// dropped on such a failure (the wipe-safe behaviour is preserved); the primary data is untouched.</summary>
    private void TryAppendAudit(string auditPath, AuditEntry entry)
    {
        try { _audit.Append(auditPath, entry); }
        catch { /* audit is secondary to the already-committed data; never crash the operation, never wipe */ }
    }

    public IReadOnlyList<RevisionInfo> ListMasterlistRevisions(string customer) =>
        _revisions.List(Paths.MasterlistRevHistFolder(customer));

    public IReadOnlyList<RevisionInfo> ListModelRevisions(string customer, string modelName) =>
        _revisions.ListAll(_modelPaths.ModelRevHistFolder(customer, modelName)); // dual-read (wrapped + legacy)

    public IReadOnlyList<AuditEntry> ReadMasterlistAudit(string customer) =>
        _audit.Read(Paths.MasterlistAuditLogPath(customer));

    public IReadOnlyList<AuditEntry> ReadModelAudit(string customer) =>
        _audit.Read(_modelPaths.ModelsAuditLogPath(customer));

    public PfmeaMasterList? LoadMasterlistRevision(string customer, int number) =>
        LoadRevision(Paths.MasterlistRevHistFolder(customer), number);

    public PfmeaMasterList? LoadModelRevision(string customer, string modelName, int number) =>
        LoadRevisionDual(_modelPaths.ModelRevHistFolder(customer, modelName), number);

    private PfmeaMasterList? LoadRevision(string revHistFolder, int number)
    {
        try
        {
            var json = _revisions.ReadSnapshot(revHistFolder, number);
            return JsonSerializer.Deserialize<PfmeaMasterList>(json, RevisionJson.Options);
        }
        catch (Exception)
        {
            return null; // missing or malformed snapshot
        }
    }

    /// <summary>Loads a revision via dual-read (unwraps a wrapped envelope's data, or returns a legacy raw
    /// snapshot verbatim). Used for model revisions, which may be wrapped (merged) or legacy (pre-migration).</summary>
    private PfmeaMasterList? LoadRevisionDual(string revHistFolder, int number)
    {
        try
        {
            var json = _revisions.ReadSnapshotData(revHistFolder, number);
            return json == null ? null : JsonSerializer.Deserialize<PfmeaMasterList>(json, RevisionJson.Options);
        }
        catch (Exception)
        {
            return null; // missing or malformed snapshot
        }
    }

    /// <summary>
    /// Restores the Masterlist to an earlier revision: if the snapshot already matches the live JSON
    /// nothing happens (Changed=false); otherwise the live JSON is overwritten byte-for-byte with the
    /// snapshot, a NEW revision is recorded (history stays append-only), and a "Restore Revision" audit
    /// entry is appended. No model is touched.
    /// </summary>
    public Result<RestoreOutcome> RestoreMasterlistRevision(string customer, int number, string user)
    {
        string snapshot;
        try
        {
            snapshot = _revisions.ReadSnapshot(Paths.MasterlistRevHistFolder(customer), number);
        }
        catch (Exception ex)
        {
            return Result<RestoreOutcome>.Fail(ErrorCode.JsonNotFound,
                $"Revision {number} could not be read: {ex.Message}");
        }

        var live = Paths.PfmeaJsonPath(customer);
        var liveText = File.Exists(live) ? File.ReadAllText(live) : null;
        if (string.Equals(liveText, snapshot, StringComparison.Ordinal))
            return Result<RestoreOutcome>.Ok(new RestoreOutcome(false, 0));

        try
        {
            JsonBackupStore.WriteAtomic(live, snapshot);
        }
        catch (Exception ex)
        {
            return Result<RestoreOutcome>.Fail(ErrorCode.WriteFailed,
                $"Could not write the Masterlist JSON: {ex.Message}");
        }

        int newRev;
        try
        {
            newRev = RecordMasterlistRevision(customer);
        }
        catch (Exception ex)
        {
            return Result<RestoreOutcome>.Fail(ErrorCode.WriteFailed,
                $"Masterlist was restored but the new revision could not be recorded: {ex.Message}");
        }
        if (newRev == 0)
            return Result<RestoreOutcome>.Fail(ErrorCode.WriteFailed,
                "Masterlist was restored but the new revision could not be recorded.");

        AppendMasterlistAudit(customer, new AuditEntry(
            DateTimeOffset.UtcNow, user, "Restore Revision", $"Rev {number:000}",
            "Restored Masterlist from revision history", Array.Empty<string>(), newRev));

        return Result<RestoreOutcome>.Ok(new RestoreOutcome(true, newRev));
    }

    // ===================================================================================================
    // Phase G — MERGED masterlist history/restore. The masterlist is now ONE global merged document, so a
    // revision is a whole-merged snapshot (all customers) and restore reverts the WHOLE merged masterlist.
    // These are NEW methods alongside the frozen per-customer ones above; the app calls these in merged mode.
    // ===================================================================================================

    /// <summary>Records a global merged masterlist revision (whole-merged snapshot); returns its number.</summary>
    public int RecordMergedMasterlistRevision(string action, string? comment) =>
        _revisions.WriteWrapped(P.MasterRevHistFolder, new RevisionEnvelope
        {
            Timestamp = DateTimeOffset.UtcNow,
            User = Environment.UserName,
            Action = action,
            Comment = comment,
            Data = JsonNode.Parse(_merged.SerializeSnapshot(_merged.Capture()))
        });

    public IReadOnlyList<RevisionInfo> ListMergedMasterlistRevisions() =>
        _revisions.ListAll(P.MasterRevHistFolder);

    public IReadOnlyList<AuditEntry> ReadMergedMasterlistAudit() => _audit.Read(P.MasterAuditLogPath);

    public void AppendMergedMasterlistAudit(AuditEntry entry) => TryAppendAudit(P.MasterAuditLogPath, entry);

    /// <summary>The full envelope for a merged revision (incl. the PreMerge flag), or null if missing.</summary>
    public RevisionEnvelope? LoadMergedRevisionEnvelope(int number) =>
        _revisions.ReadEnvelope(P.MasterRevHistFolder, number);

    /// <summary>The whole-merged snapshot for a revision, or null if missing or if it is a pre-merge
    /// (single-customer, untagged) revision — those are view-only and not restorable into the merged layout.</summary>
    public MergedMasterlistSnapshot? LoadMergedSnapshot(int number)
    {
        var env = _revisions.ReadEnvelope(P.MasterRevHistFolder, number);
        if (env?.Data == null || env.PreMerge) return null;
        return _merged.DeserializeSnapshot(env.Data.ToJsonString());
    }

    /// <summary>Renders a merged revision as a single-customer <see cref="PfmeaMasterList"/> for the History/
    /// View/Compare window. A pre-merge revision's data already IS a single-customer masterlist (the origin
    /// customer's old state) so it's returned as-is; a merged revision is projected down to <paramref name="customer"/>.</summary>
    public PfmeaMasterList? LoadMergedRevisionForView(int number, string customer)
    {
        var env = _revisions.ReadEnvelope(P.MasterRevHistFolder, number);
        if (env?.Data == null) return null;
        if (env.PreMerge)
        {
            try { return JsonSerializer.Deserialize<PfmeaMasterList>(env.Data.ToJsonString(), RevisionJson.Options); }
            catch { return null; }
        }
        var snap = _merged.DeserializeSnapshot(env.Data.ToJsonString());
        return snap == null ? null : _merged.ProjectSnapshot(snap, customer);
    }

    /// <summary>Restores the WHOLE merged masterlist (all customers) to a revision. A pre-merge revision is
    /// rejected (view-only); an identical-to-live snapshot is a no-op (Changed=false); otherwise every PFMEA
    /// cell + Cover + Metadata is reverted, a NEW revision is recorded (append-only), and an audit entry written.</summary>
    public Result<RestoreOutcome> RestoreMergedMasterlistRevision(int number, string user)
    {
        var env = _revisions.ReadEnvelope(P.MasterRevHistFolder, number);
        if (env == null)
            return Result<RestoreOutcome>.Fail(ErrorCode.JsonNotFound, $"Revision {number} not found.");
        if (env.PreMerge)
            return Result<RestoreOutcome>.Fail(ErrorCode.ValidationFailed,
                $"Revision {number} pre-dates the customer merge and is view-only (not restorable into the merged masterlist).");

        var snapshot = env.Data == null ? null : _merged.DeserializeSnapshot(env.Data.ToJsonString());
        if (snapshot == null)
            return Result<RestoreOutcome>.Fail(ErrorCode.JsonMalformed, $"Revision {number} could not be read as a merged snapshot.");

        if (string.Equals(_merged.SerializeSnapshot(_merged.Capture()), _merged.SerializeSnapshot(snapshot), StringComparison.Ordinal))
            return Result<RestoreOutcome>.Ok(new RestoreOutcome(false, 0)); // no-op: snapshot already == live

        try { _merged.Restore(snapshot); }
        catch (Exception ex)
        {
            return Result<RestoreOutcome>.Fail(ErrorCode.WriteFailed, $"Could not restore the merged masterlist: {ex.Message}");
        }

        int newRev = RecordMergedMasterlistRevision("restore", $"Restored merged masterlist from revision {number:000000}");
        AppendMergedMasterlistAudit(new AuditEntry(
            DateTimeOffset.UtcNow, user, "Restore Revision", $"Rev {number:000000}",
            "Restored the merged masterlist from revision history", Array.Empty<string>(), newRev,
            PPAPStoragePaths.MergedCustomerSentinel));
        return Result<RestoreOutcome>.Ok(new RestoreOutcome(true, newRev));
    }
}
