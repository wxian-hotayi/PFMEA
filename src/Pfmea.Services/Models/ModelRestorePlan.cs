using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>One differing row inside a conflicting process item. <see cref="ChangedColumns"/> is filled
/// for the "content changed" reason; empty for structural reasons.</summary>
public sealed record RestoreRowDiff(int SourceRowIndex, string RowLabel, IReadOnlyList<string> ChangedColumns, string Reason);

/// <summary>A process item that cannot be reverted because the Masterlist owns drifted content/structure.</summary>
public sealed record RestoreConflict(string Sheet, string Code, string Name, IReadOnlyList<RestoreRowDiff> Rows);

/// <summary>
/// The outcome of analysing a model restore: the model to save (<see cref="Result"/>), which process
/// items will actually revert, which conflict with the current Masterlist (kept at current), and whether
/// the restore would actually change anything. <see cref="ChangesAnything"/> is false when every
/// difference is a kept conflict, so saving would only create a no-op revision — don't.
/// </summary>
public sealed record ModelRestorePlan(
    PfmeaMasterList Result,
    IReadOnlyList<string> RevertedItems,
    IReadOnlyList<RestoreConflict> Conflicts,
    bool ChangesAnything)
{
    public bool AnyReverted => RevertedItems.Count > 0;
    public bool AnyConflicts => Conflicts.Count > 0;
}
