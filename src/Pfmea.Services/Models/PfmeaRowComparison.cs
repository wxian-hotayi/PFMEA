using System.Reflection;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Content comparison for <see cref="PfmeaRow"/>: which columns differ, and whole-row / row-list
/// equality. Compares every string column (reflected, so a new column is covered automatically) plus
/// the <see cref="PfmeaRow.SourceRowIndex"/>; null and blank are treated as equal. Used to decide
/// Masterlist-owned content drift in the restore logic.
/// </summary>
public static class PfmeaRowComparison
{
    private static readonly PropertyInfo[] StringProps =
        typeof(PfmeaRow).GetProperties()
            // Customer is an origin/provenance tag (row.Customer == owning item.Customer), NOT row content —
            // it must never count as a content change, or model-restore conflict detection and revision diffs
            // would mis-flag every row when comparing against a pre-Phase-G snapshot (which lacks the tag).
            .Where(p => p.PropertyType == typeof(string) && p.CanRead && p.Name != nameof(PfmeaRow.Customer))
            .OrderBy(p => p.MetadataToken)
            .ToArray();

    /// <summary>The names of the string columns whose (normalized) values differ between a and b.</summary>
    public static IReadOnlyList<string> ChangedColumns(PfmeaRow a, PfmeaRow b)
    {
        var changed = new List<string>();
        foreach (var p in StringProps)
        {
            var va = Norm((string?)p.GetValue(a));
            var vb = Norm((string?)p.GetValue(b));
            if (!string.Equals(va, vb, StringComparison.Ordinal))
                changed.Add(p.Name);
        }
        return changed;
    }

    /// <summary>True when two rows have the same SourceRowIndex and identical content in every column.</summary>
    public static bool RowsEqual(PfmeaRow a, PfmeaRow b)
    {
        if (a.SourceRowIndex != b.SourceRowIndex) return false;
        foreach (var p in StringProps)
            if (!string.Equals(Norm((string?)p.GetValue(a)), Norm((string?)p.GetValue(b)), StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>True when two row lists are equal element-by-element (count, order, content).</summary>
    public static bool RowListsEqual(IReadOnlyList<PfmeaRow> a, IReadOnlyList<PfmeaRow> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!RowsEqual(a[i], b[i])) return false;
        return true;
    }

    private static string Norm(string? s) => string.IsNullOrWhiteSpace(s) ? string.Empty : s;
}
