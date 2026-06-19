using System.Text.Json;
using Pfmea.Services.Storage;

namespace Pfmea.Services.Revisions;

/// <summary>Append-only reader/writer for an audit_log.json (a JSON array of <see cref="AuditEntry"/>).
/// Writes atomically via the shared <see cref="JsonBackupStore"/>; a missing or unreadable file reads
/// as empty.</summary>
public sealed class AuditLog
{
    /// <summary>Lenient read for DISPLAY: a missing OR unreadable/corrupt file reads as empty. Never used
    /// as the basis for a rewrite (see <see cref="Append"/>/<see cref="ReadStrict"/>).</summary>
    public IReadOnlyList<AuditEntry> Read(string auditPath)
    {
        if (!File.Exists(auditPath)) return Array.Empty<AuditEntry>();
        try
        {
            var entries = JsonSerializer.Deserialize<List<AuditEntry>>(
                File.ReadAllText(auditPath), RevisionJson.Options);
            return entries ?? new List<AuditEntry>();
        }
        catch (Exception)
        {
            return Array.Empty<AuditEntry>();
        }
    }

    /// <summary>Strict read used before any rewrite: a MISSING file reads as empty (fine — first write),
    /// but an EXISTING file that cannot be opened/parsed THROWS instead of returning empty. This is the
    /// Phase-G V6 guard: a transient lock or momentary corruption must never let a subsequent write
    /// overwrite the whole log with a single entry.</summary>
    public IReadOnlyList<AuditEntry> ReadStrict(string auditPath)
    {
        if (!File.Exists(auditPath)) return Array.Empty<AuditEntry>();
        var text = File.ReadAllText(auditPath); // IOException on lock propagates -> caller aborts the write
        var entries = JsonSerializer.Deserialize<List<AuditEntry>>(text, RevisionJson.Options);
        return entries ?? throw new InvalidDataException($"Audit log '{auditPath}' parsed to null; refusing to overwrite.");
    }

    /// <summary>Appends one entry. Reads the existing log STRICTLY first, so a corrupt/locked existing
    /// file aborts the append (throws) rather than silently wiping history.</summary>
    public void Append(string auditPath, AuditEntry entry)
    {
        var entries = new List<AuditEntry>(ReadStrict(auditPath)) { entry };
        var json = JsonSerializer.Serialize(entries, RevisionJson.Options);
        JsonBackupStore.WriteAtomic(auditPath, json); // creates the directory + atomic move
    }

    /// <summary>Writes the entire log in ONE atomic pass (no read). Used by the migrator to build the
    /// merged global audit log from many sources without the O(n²) read-modify-rewrite-per-entry pattern
    /// and without re-exposing the concurrency-wipe window.</summary>
    public void WriteAll(string auditPath, IReadOnlyList<AuditEntry> entries)
    {
        var json = JsonSerializer.Serialize(entries, RevisionJson.Options);
        JsonBackupStore.WriteAtomic(auditPath, json);
    }
}
