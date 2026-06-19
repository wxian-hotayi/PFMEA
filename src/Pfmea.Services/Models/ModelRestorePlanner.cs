using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Plans a partial, content-protected model restore. A process item in the restore target reverts only
/// when reconciling it against the current Masterlist is a no-op (its content already matches — it
/// differs only in Special-row selection / order). Otherwise it conflicts (Masterlist content/structure
/// drift) and the current model's version is kept. Items present only in the current model are kept too.
/// Reuses the tested <see cref="ModelReconciler"/> and <see cref="PfmeaRowComparison"/>.
/// </summary>
public static class ModelRestorePlanner
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    public static ModelRestorePlan Plan(PfmeaMasterList target, PfmeaMasterList master, PfmeaMasterList current)
    {
        var result = Clone(target);
        var reverted = new List<string>();
        var conflicts = new List<RestoreConflict>();

        // The restore changes nothing if the assembled result equals the current model. The cover reverts
        // to the target's, so a cover difference also counts. Used to skip a no-op revision.
        var changed = !CoverEqual(target.Cover, current.Cover);

        foreach (var key in SheetKeys)
        {
            if (!result.Sheets.TryGetValue(key, out var resultSheet)) continue;
            var targetItems = target.Sheets.TryGetValue(key, out var ts) ? ts.ProcessItems : new List<ProcessItem>();
            var masterItems = master.Sheets.TryGetValue(key, out var ms) ? ms.ProcessItems : new List<ProcessItem>();
            var currentItems = current.Sheets.TryGetValue(key, out var cs) ? cs.ProcessItems : new List<ProcessItem>();

            var assembled = new List<ProcessItem>();

            foreach (var targetItem in targetItems)
            {
                var masterItem = masterItems.FirstOrDefault(p => CodeEq(p.Code, targetItem.Code));
                var currentItem = currentItems.FirstOrDefault(p => CodeEq(p.Code, targetItem.Code));

                if (masterItem == null)
                {
                    conflicts.Add(new RestoreConflict(key, targetItem.Code, targetItem.Name,
                        new[] { new RestoreRowDiff(0, targetItem.Name, Array.Empty<string>(), "item removed in Masterlist") }));
                    if (currentItem != null) assembled.Add(Clone(currentItem));
                    continue;
                }

                var reconciled = ModelReconciler.Reconcile(targetItem, masterItem);
                if (PfmeaRowComparison.RowListsEqual(reconciled, targetItem.Rows))
                {
                    assembled.Add(Clone(targetItem)); // allowed — revert to the snapshot's selection/order
                    if (currentItem == null || !ItemRowsEqual(targetItem, currentItem))
                        reverted.Add($"{key} • {targetItem.Code}");
                }
                else
                {
                    conflicts.Add(new RestoreConflict(key, targetItem.Code, targetItem.Name,
                        DiffRows(targetItem, masterItem)));
                    if (currentItem != null) assembled.Add(Clone(currentItem)); // keep current content
                }
            }

            // Process items the current model has but the snapshot doesn't (added later) are kept.
            foreach (var currentItem in currentItems)
                if (!targetItems.Any(p => CodeEq(p.Code, currentItem.Code)))
                    assembled.Add(Clone(currentItem));

            if (!changed && !ProcessItemListsEqual(assembled, currentItems)) changed = true;
            resultSheet.ProcessItems = assembled;
        }

        return new ModelRestorePlan(result, reverted, conflicts, changed);
    }

    /// <summary>True when two process-item lists are equal in count, order, code, and content
    /// (Name + ExternalReference + rows) — i.e. the restored sheet would be identical to the current.</summary>
    private static bool ProcessItemListsEqual(IReadOnlyList<ProcessItem> a, IReadOnlyList<ProcessItem> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!CodeEq(a[i].Code, b[i].Code) || !ItemRowsEqual(a[i], b[i])) return false;
        return true;
    }

    private static bool CoverEqual(PfmeaCoverInfo? a, PfmeaCoverInfo? b) =>
        string.Equals(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b), StringComparison.Ordinal);

    private static IReadOnlyList<RestoreRowDiff> DiffRows(ProcessItem targetItem, ProcessItem masterItem)
    {
        var byIndex = new Dictionary<int, Queue<PfmeaRow>>();
        foreach (var mr in masterItem.Rows)
        {
            if (!byIndex.TryGetValue(mr.SourceRowIndex, out var q))
                byIndex[mr.SourceRowIndex] = q = new Queue<PfmeaRow>();
            q.Enqueue(mr);
        }

        var consumed = new HashSet<PfmeaRow>(ReferenceEqualityComparer.Instance);
        var diffs = new List<RestoreRowDiff>();

        foreach (var tr in targetItem.Rows)
        {
            if (byIndex.TryGetValue(tr.SourceRowIndex, out var q) && q.Count > 0)
            {
                var mr = q.Dequeue();
                consumed.Add(mr);
                var changed = PfmeaRowComparison.ChangedColumns(tr, mr);
                if (changed.Count > 0)
                    diffs.Add(new RestoreRowDiff(tr.SourceRowIndex, Label(tr), changed, "content changed"));
            }
            else
            {
                diffs.Add(new RestoreRowDiff(tr.SourceRowIndex, Label(tr), Array.Empty<string>(), "removed in Masterlist"));
            }
        }

        foreach (var mr in masterItem.Rows)
        {
            if (consumed.Contains(mr)) continue;
            diffs.Add(new RestoreRowDiff(mr.SourceRowIndex, Label(mr), Array.Empty<string>(), "new mandatory row in Masterlist"));
        }

        return diffs;
    }

    private static bool ItemRowsEqual(ProcessItem a, ProcessItem b) =>
        string.Equals(a.Name, b.Name, StringComparison.Ordinal) &&
        string.Equals(a.ExternalReference, b.ExternalReference, StringComparison.Ordinal) &&
        PfmeaRowComparison.RowListsEqual(a.Rows, b.Rows);

    private static string Label(PfmeaRow r) =>
        FirstNonEmpty(r.ProcessStep, r.ProcessWorkElement, r.FailureMode) ?? $"row @{r.SourceRowIndex}";

    private static string? FirstNonEmpty(params string?[] vals) =>
        vals.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static bool CodeEq(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}
