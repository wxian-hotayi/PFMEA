namespace Pfmea.Services.Revisions;

/// <summary>What a caller supplies to describe an action; the save layer stamps timestamp, user and
/// revision number to turn this into a full <see cref="AuditEntry"/>.</summary>
public sealed record AuditContext(
    string Action,
    string Target,
    string Details,
    IReadOnlyList<string>? AffectedModels = null);
