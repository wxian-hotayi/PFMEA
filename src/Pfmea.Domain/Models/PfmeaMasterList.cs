namespace Pfmea.Domain.Models;

public class PfmeaMasterList
{
    public string SchemaVersion { get; set; } = Schema.PfmeaJsonSchema.CurrentVersion;
    public string Customer { get; set; } = string.Empty;
    public PfmeaCoverInfo? Cover { get; set; }
    public Dictionary<string, PfmeaSheet> Sheets { get; set; } = new()
    {
        { "SMT",      new PfmeaSheet() },
        { "BE",       new PfmeaSheet() },
        { "Shipping", new PfmeaSheet() }
    };
    public PfmeaMetadata Metadata { get; set; } = new();

    public PfmeaSheet GetSheet(SheetCategory category) => category switch
    {
        SheetCategory.Smt      => Sheets["SMT"],
        SheetCategory.Be       => Sheets["BE"],
        SheetCategory.Shipping => Sheets["Shipping"],
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    public bool IsEmpty() =>
        Sheets.Values.All(s => s.ProcessItems.Count == 0);

    public static PfmeaMasterList CreateEmpty(string customer, string? linkedXlsxRelativePath)
    {
        var now = DateTimeOffset.UtcNow;
        return new PfmeaMasterList
        {
            Customer = customer,
            Cover = null,
            Metadata = new PfmeaMetadata
            {
                CreatedAt = now,
                LastModifiedAt = now,
                LastSyncedAt = null,
                LastSyncDirection = null,
                LinkedXlsxRelativePath = linkedXlsxRelativePath
            }
        };
    }
}
