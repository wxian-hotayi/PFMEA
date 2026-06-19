namespace Pfmea.Domain.Models;

public class ProcessItem
{
    /// <summary>Origin-customer tag (Phase G merge). Authoritative attribution for this process item in
    /// the merged masterlist union; overlapping <see cref="Code"/> values across customers coexist because
    /// they carry distinct Customer tags. Empty for per-customer Model documents (the model's folder is the
    /// attribution there). Backfilled from the document customer by <c>PfmeaJson.EnsureCanonicalShape</c>.</summary>
    public string Customer { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ExternalReference { get; set; }
    public List<PfmeaRow> Rows { get; set; } = new();
}
