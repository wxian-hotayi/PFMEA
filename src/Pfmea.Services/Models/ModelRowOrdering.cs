using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Ordering helper for the model row-selection editor. Presents a process item's Masterlist rows in the
/// MODEL's current order (so reopening the editor reflects the user's saved sequence), with any Masterlist
/// rows the model does not yet include appended in Masterlist order. The Masterlist is never mutated — row
/// order is a per-model customization (masterlist is masterlist, models are models).
/// </summary>
public static class ModelRowOrdering
{
    /// <summary>
    /// Returns <paramref name="masterRows"/> reordered so that rows present in <paramref name="modelRows"/>
    /// (matched by <see cref="PfmeaRow.SourceRowIndex"/>) come first in the model's order, then the rest in
    /// Masterlist order. Hands back the Masterlist row instances (the caller deep-clones as needed); neither
    /// input list is modified.
    /// </summary>
    public static List<PfmeaRow> OrderMasterRowsByModel(
        IReadOnlyList<PfmeaRow> masterRows, IReadOnlyList<PfmeaRow> modelRows)
    {
        var modelOrder = new Dictionary<int, int>();
        foreach (var r in modelRows)
            if (!modelOrder.ContainsKey(r.SourceRowIndex))
                modelOrder[r.SourceRowIndex] = modelOrder.Count;

        // OrderBy is stable, so rows the model doesn't include (all keyed int.MaxValue) keep Masterlist order.
        return masterRows
            .OrderBy(r => modelOrder.TryGetValue(r.SourceRowIndex, out var pos) ? pos : int.MaxValue)
            .ToList();
    }
}
