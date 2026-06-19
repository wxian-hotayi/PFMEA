using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Pfmea.Services.Revisions;

/// <summary>
/// Phase G target revision format — the mandatory metadata wrapper around a snapshot:
/// <c>{ revision, timestamp, user, action, comment, data }</c>. <see cref="Data"/> holds the raw
/// snapshot (a serialized <c>PfmeaMasterList</c> for masterlist/model revisions). Written as
/// <c>Rev_NNNNNN.json</c> (6-digit) and never pruned. Legacy raw <c>rev_NNN.json</c> snapshots have no
/// envelope; <see cref="RevisionStore"/>'s dual-read synthesizes one with <see cref="PreMerge"/> = true.
/// </summary>
public sealed class RevisionEnvelope
{
    /// <summary>Zero-padded 6-digit revision id, e.g. "000001". Mirrors the file's sequence number.</summary>
    public string Revision { get; set; } = string.Empty;

    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Acting user (Environment.UserName at write time, or backfilled from audit on migration).</summary>
    public string User { get; set; } = string.Empty;

    /// <summary>One of "save" | "import" | "restore". Richer labels are demoted to <see cref="Comment"/>.</summary>
    public string Action { get; set; } = "save";

    public string? Comment { get; set; }

    /// <summary>True for legacy revisions migrated in from the pre-merge per-customer history. These are
    /// single-customer, untagged snapshots — surfaced as history but gated non-restorable into the merged
    /// layout (Phase G decision).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PreMerge { get; set; }

    /// <summary>Origin customer for a <see cref="PreMerge"/> revision (e.g. "M1").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? OriginCustomer { get; set; }

    /// <summary>The snapshot payload (a JSON object — the serialized masterlist/model at that revision).</summary>
    public JsonNode? Data { get; set; }
}
