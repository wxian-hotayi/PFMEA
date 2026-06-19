using Pfmea.Services.Sync;

namespace Pfmea.Services.Models;

/// <summary>
/// The sync standing of one model: how its JSON compares to its generated Excel, plus any structural
/// validation errors against the Masterlist. <see cref="SyncState.Invalid"/> means the Excel cannot be
/// imported (it has process items/rows the Masterlist does not define) — a validation failure, not a
/// normal value drift.
/// </summary>
public sealed record ModelSyncStatus(
    string ModelName,
    SyncState State,
    int MismatchCount,
    IReadOnlyList<string> ValidationErrors)
{
    /// <summary>Excel may be imported / reconciled only when it passed structural validation.</summary>
    public bool IsImportable => State != SyncState.Invalid;

    public static ModelSyncStatus Valid(string name, SyncState state, int mismatches) =>
        new(name, state, mismatches, System.Array.Empty<string>());

    public static ModelSyncStatus Invalid(string name, IReadOnlyList<string> errors) =>
        new(name, SyncState.Invalid, 0, errors);
}
