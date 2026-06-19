namespace Pfmea.Domain.Models;

public class PfmeaMetadata
{
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastModifiedAt { get; set; }
    public DateTimeOffset? LastSyncedAt { get; set; }
    public string? LastSyncDirection { get; set; }
    public string? LinkedXlsxRelativePath { get; set; }
}
