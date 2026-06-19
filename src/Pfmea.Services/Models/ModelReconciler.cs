using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Reconciles a model's copy of a process item against the latest Masterlist version using the
/// least-destructive update path:
/// <list type="bullet">
/// <item>Matched rows keep their position in the model but take the Masterlist's current content + Tag
/// (so field edits and tag changes propagate, and a Special↔General flip neither removes nor
/// re-creates the row).</item>
/// <item>Rows whose Masterlist source was deleted are dropped.</item>
/// <item>New Masterlist <b>General</b> (mandatory) rows are appended; new <b>Special</b> (optional)
/// rows are NOT auto-added because the user never chose them.</item>
/// </list>
/// The model's own row order is preserved. Rows are matched by <see cref="PfmeaRow.SourceRowIndex"/>
/// (the identity the Models feature already uses), FIFO per index so duplicate/zero indices stay stable.
/// </summary>
public static class ModelReconciler
{
    /// <summary>Returns the reconciled rows (deep clones) for the model's process item.</summary>
    public static List<PfmeaRow> Reconcile(ProcessItem modelItem, ProcessItem masterItem)
    {
        var byIndex = new Dictionary<int, Queue<PfmeaRow>>();
        foreach (var mr in masterItem.Rows)
        {
            if (!byIndex.TryGetValue(mr.SourceRowIndex, out var q))
                byIndex[mr.SourceRowIndex] = q = new Queue<PfmeaRow>();
            q.Enqueue(mr);
        }

        var consumed = new HashSet<PfmeaRow>(ReferenceEqualityComparer.Instance);
        var result = new List<PfmeaRow>();

        // 1) Walk the model's rows in their existing order, taking the Masterlist's current content.
        foreach (var modelRow in modelItem.Rows)
        {
            if (byIndex.TryGetValue(modelRow.SourceRowIndex, out var q) && q.Count > 0)
            {
                var master = q.Dequeue();
                consumed.Add(master);
                result.Add(Clone(master));
            }
            // else: the Masterlist row was deleted -> drop it from the model.
        }

        // 2) Append all new Masterlist rows not already present, in Masterlist order.
        foreach (var mr in masterItem.Rows)
        {
            if (consumed.Contains(mr)) continue;
            result.Add(Clone(mr));
        }

        return result;
    }

    private static PfmeaRow Clone(PfmeaRow source) =>
        JsonSerializer.Deserialize<PfmeaRow>(JsonSerializer.Serialize(source)) ?? new PfmeaRow();
}
