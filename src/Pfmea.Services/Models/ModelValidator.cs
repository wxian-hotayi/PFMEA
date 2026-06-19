using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Validates that a model Excel can be rebuilt from the Masterlist (the only source of truth).
/// The Excel is inspected ONLY for which process items it references (by Code); a model is
/// rebuildable iff every referenced Code exists in the corresponding Masterlist sheet. Row
/// contents, counts, order, and the cover page are never validated.
/// </summary>
public static class ModelValidator
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    /// <summary>
    /// Returns one error per process-item Code in the Excel that is missing from the Masterlist.
    /// An empty list means the model can be rebuilt.
    /// </summary>
    public static IReadOnlyList<string> Validate(PfmeaMasterList modelFromXlsx, PfmeaMasterList masterlist)
    {
        var errors = new List<string>();

        foreach (var sheetKey in SheetKeys)
        {
            var modelSheet = modelFromXlsx.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();
            var masterSheet = masterlist.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();

            var masterCodes = new HashSet<string>(
                masterSheet.ProcessItems.Select(mi => (mi.Code ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var modelItem in modelSheet.ProcessItems)
            {
                var code = (modelItem.Code ?? string.Empty).Trim();
                if (!masterCodes.Contains(code))
                    errors.Add(
                        $"Process Item \"{Describe(modelItem.Name, code)}\" was found in the Excel but " +
                        "does not exist in the Masterlist, so the model cannot be rebuilt.");
            }
        }

        return errors;
    }

    private static string Describe(string? name, string? code)
    {
        var n = string.IsNullOrWhiteSpace(name) ? null : name!.Trim();
        var c = string.IsNullOrWhiteSpace(code) ? null : code!.Trim();
        if (n != null && c != null) return $"{c} - {n}";
        return n ?? c ?? "(unnamed)";
    }
}
