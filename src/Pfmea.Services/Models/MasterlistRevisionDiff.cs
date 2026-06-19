using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>A process item present in both revisions whose content differs; carries the target version
/// (the content to propagate to models after a restore).</summary>
public sealed record MasterlistChangedItem(string Sheet, ProcessItem TargetItem);

/// <summary>A sheet+code reference to a process item.</summary>
public sealed record MasterlistItemRef(string Sheet, string Code);

/// <summary>What changes between the current Masterlist and a restore target.</summary>
public sealed record MasterlistDiff(
    IReadOnlyList<MasterlistChangedItem> Changed,
    IReadOnlyList<MasterlistItemRef> Removed,
    IReadOnlyList<MasterlistItemRef> Added);

/// <summary>
/// Diffs the current Masterlist against a restore-target revision, per process item (matched by Code
/// within a sheet): <c>Changed</c> = content differs (propagate the target version), <c>Removed</c> =
/// present now but gone in the target (remove from models), <c>Added</c> = absent now but in the target
/// (reported only — re-added items are not injected into existing models).
/// </summary>
public static class MasterlistRevisionDiff
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    public static MasterlistDiff Compute(PfmeaMasterList current, PfmeaMasterList target)
    {
        var changed = new List<MasterlistChangedItem>();
        var removed = new List<MasterlistItemRef>();
        var added = new List<MasterlistItemRef>();

        foreach (var key in SheetKeys)
        {
            var curItems = current.Sheets.TryGetValue(key, out var c) ? c.ProcessItems : new List<ProcessItem>();
            var tgtItems = target.Sheets.TryGetValue(key, out var t) ? t.ProcessItems : new List<ProcessItem>();

            foreach (var cur in curItems)
            {
                var tgt = tgtItems.FirstOrDefault(p => CodeEq(p.Code, cur.Code));
                if (tgt == null) { removed.Add(new MasterlistItemRef(key, cur.Code)); continue; }
                if (!string.Equals(cur.Name, tgt.Name, StringComparison.Ordinal) ||
                    !string.Equals(cur.ExternalReference, tgt.ExternalReference, StringComparison.Ordinal) ||
                    !PfmeaRowComparison.RowListsEqual(cur.Rows, tgt.Rows))
                    changed.Add(new MasterlistChangedItem(key, tgt));
            }

            foreach (var tgt in tgtItems)
                if (!curItems.Any(p => CodeEq(p.Code, tgt.Code)))
                    added.Add(new MasterlistItemRef(key, tgt.Code));
        }

        return new MasterlistDiff(changed, removed, added);
    }

    private static bool CodeEq(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
