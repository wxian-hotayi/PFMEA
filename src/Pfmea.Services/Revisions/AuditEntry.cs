namespace Pfmea.Services.Revisions;

/// <summary>One human-readable audit-trail entry. Stored as an element of audit_log.json.
/// <paramref name="Customer"/> (Phase G) tags an entry in the merged global masterlist audit with its
/// origin customer; it is a trailing optional so the existing 7-argument call sites and on-disk files
/// (which lack it → default "") keep working unchanged.</summary>
public sealed record AuditEntry(
    DateTimeOffset Timestamp,
    string User,
    string Action,
    string Target,
    string Details,
    IReadOnlyList<string> AffectedModels,
    int Revision,
    string Customer = "");
