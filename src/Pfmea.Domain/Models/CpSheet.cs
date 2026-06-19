namespace Pfmea.Domain.Models;

/// <summary>A Control-Plan line sheet (the CP equivalent of <see cref="PfmeaSheet"/>) — the on-disk shape
/// of one <c>CP_{LINE}.json</c> cell. Data-preservation only until the deferred CP module is built.</summary>
public sealed class CpSheet
{
    public List<CpRow> Rows { get; set; } = new();
}
