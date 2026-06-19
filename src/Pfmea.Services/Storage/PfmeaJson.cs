using System.Text.Json;
using System.Text.Json.Serialization;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Storage;

/// <summary>
/// Shared JSON serialization for the PFMEA repositories. Centralizes the serializer options and the
/// post-load canonical-shape normalization so the Masterlist and Model repositories cannot drift apart
/// in how they read/write data. The options reproduce exactly what each repository used before:
/// indented output, camelCase property names, the default (null) dictionary-key policy so the sheet
/// keys ("SMT"/"BE"/"Shipping") are written verbatim, and enum values as camelCase strings.
/// </summary>
internal static class PfmeaJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>
    /// Normalizes a freshly-deserialized master list so older/partial files load cleanly: fills in the
    /// customer, seeds any missing sheet, defaults a blank row Tag to "General" (Tag was added after the
    /// first files were written; this matches the Excel reader/writer default), and backfills the Phase-G
    /// per-item/per-row Customer tag from <paramref name="customer"/> so older files (and per-customer
    /// model files) load with their origin-customer attribution intact.
    /// </summary>
    public static void EnsureCanonicalShape(PfmeaMasterList ml, string customer)
    {
        if (string.IsNullOrEmpty(ml.Customer)) ml.Customer = customer;
        foreach (var key in PfmeaSheets.Keys)
        {
            if (!ml.Sheets.ContainsKey(key))
                ml.Sheets[key] = new PfmeaSheet();
        }
        foreach (var sheet in ml.Sheets.Values)
            foreach (var item in sheet.ProcessItems)
            {
                if (string.IsNullOrWhiteSpace(item.Customer)) item.Customer = customer;
                foreach (var row in item.Rows)
                {
                    if (string.IsNullOrWhiteSpace(row.Tag))
                        row.Tag = "General";
                    if (string.IsNullOrWhiteSpace(row.Customer))
                        row.Customer = item.Customer;
                }
            }
    }
}
