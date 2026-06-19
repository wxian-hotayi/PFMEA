using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Builds a fresh model from the Masterlist (the only source of truth), used when a manually-created
/// or JSON-missing model Excel is rebuilt. A full overwrite — unlike <see cref="ModelReconciler"/>,
/// which least-destructively merges Masterlist edits into an existing model.
/// <list type="bullet">
/// <item>Process items: only those the reference (Excel) targets by <c>Code</c>, taken from the
/// Masterlist in Masterlist order.</item>
/// <item>Rows: all of the item's Masterlist rows are included (the General/Special classification was
/// removed — every row is mandatory; the "Tag" now identifies the Customer).</item>
/// <item>Cover: the Masterlist's cover template (the Excel cover is ignored).</item>
/// </list>
/// </summary>
public static class ModelRebuilder
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    /// <summary>
    /// Returns a fresh model built from <paramref name="masterlist"/>, limited to the process-item
    /// Codes referenced by <paramref name="referenceModel"/> (the model read from its Excel).
    /// </summary>
    public static PfmeaMasterList Rebuild(PfmeaMasterList referenceModel, PfmeaMasterList masterlist, string customer)
    {
        var rebuilt = new PfmeaMasterList
        {
            Customer = customer,
            Cover = CloneCover(masterlist.Cover),
        };

        foreach (var sheetKey in SheetKeys)
        {
            var refSheet = referenceModel.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();
            var masterSheet = masterlist.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();

            var targetCodes = new HashSet<string>(
                refSheet.ProcessItems.Select(p => (p.Code ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);

            var outSheet = rebuilt.Sheets[sheetKey];
            foreach (var masterItem in masterSheet.ProcessItems)
            {
                var code = (masterItem.Code ?? string.Empty).Trim();
                if (!targetCodes.Contains(code)) continue;

                outSheet.ProcessItems.Add(new ProcessItem
                {
                    Code = masterItem.Code ?? string.Empty,
                    Name = masterItem.Name ?? string.Empty,
                    ExternalReference = masterItem.ExternalReference,
                    Rows = masterItem.Rows.Select(Clone).ToList(),
                });
            }
        }

        return rebuilt;
    }

    private static PfmeaRow Clone(PfmeaRow source) =>
        JsonSerializer.Deserialize<PfmeaRow>(JsonSerializer.Serialize(source)) ?? new PfmeaRow();

    private static PfmeaCoverInfo? CloneCover(PfmeaCoverInfo? cover)
    {
        if (cover == null) return null;
        return new PfmeaCoverInfo
        {
            Fields = cover.Fields.Select(f => new CoverField { Title = f.Title, Value = f.Value }).ToList(),
        };
    }
}
