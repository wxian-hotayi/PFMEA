namespace Pfmea.Services.Models;

/// <summary>
/// A manually-added model Excel that could NOT be auto-imported, with the reason (not a PFMEA
/// workbook, or it failed Masterlist validation). Surfaced as a flagged row in the Models list.
/// </summary>
public sealed record OrphanIssue(string Name, string Reason);

/// <summary>
/// Outcome of reconciling the model folder's unlinked Excel files (none are auto-imported):
/// <list type="bullet">
/// <item><see cref="NotImportable"/> — files that aren't valid PFMEA workbooks (with reasons).</item>
/// <item><see cref="Importable"/> — names of valid PFMEA workbooks with no JSON yet; surfaced so the
/// user can explicitly build them from the Masterlist (never auto-created).</item>
/// <item><see cref="MissingData"/> — names of models the app was already showing whose JSON has gone
/// missing (Excel still present); flagged rather than silently rebuilt.</item>
/// </list>
/// </summary>
public sealed record OrphanReconcileResult(
    IReadOnlyList<OrphanIssue> NotImportable,
    IReadOnlyList<string> MissingData,
    IReadOnlyList<string> Importable);
