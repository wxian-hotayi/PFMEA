using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;

namespace Pfmea.Services.Revisions;

/// <summary>
/// Records revision snapshots and audit entries for the Masterlist and individual models, and reads
/// them back for the Revision History UI. Snapshots are taken from the already-saved live JSON, so a
/// revision is byte-for-byte what is on disk.
/// </summary>
public interface IHistoryService
{
    int RecordMasterlistRevision(string customer);
    void AppendMasterlistAudit(string customer, AuditEntry entry);
    int RecordModelRevision(string customer, string modelName);
    void AppendModelAudit(string customer, AuditEntry entry);

    IReadOnlyList<RevisionInfo> ListMasterlistRevisions(string customer);
    IReadOnlyList<RevisionInfo> ListModelRevisions(string customer, string modelName);
    IReadOnlyList<AuditEntry> ReadMasterlistAudit(string customer);
    IReadOnlyList<AuditEntry> ReadModelAudit(string customer);

    PfmeaMasterList? LoadMasterlistRevision(string customer, int number);
    PfmeaMasterList? LoadModelRevision(string customer, string modelName, int number);
    Result<RestoreOutcome> RestoreMasterlistRevision(string customer, int number, string user);

    // Phase G — MERGED masterlist (one global merged document; a revision is a whole-merged snapshot).
    // Used by the app in merged mode; the per-customer methods above remain for the legacy layout.
    int RecordMergedMasterlistRevision(string action, string? comment);
    void AppendMergedMasterlistAudit(AuditEntry entry);
    IReadOnlyList<RevisionInfo> ListMergedMasterlistRevisions();
    IReadOnlyList<AuditEntry> ReadMergedMasterlistAudit();
    RevisionEnvelope? LoadMergedRevisionEnvelope(int number);
    MergedMasterlistSnapshot? LoadMergedSnapshot(int number);
    PfmeaMasterList? LoadMergedRevisionForView(int number, string customer);
    Result<RestoreOutcome> RestoreMergedMasterlistRevision(int number, string user);
}
