namespace Pfmea.Services.Storage;

/// <summary>Lightweight listing row for a saved model (no full row data).</summary>
public sealed record ModelSummary(
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastModifiedAt,
    int TotalRows);
