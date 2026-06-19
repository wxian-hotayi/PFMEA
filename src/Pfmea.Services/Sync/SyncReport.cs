namespace Pfmea.Services.Sync;

public enum SyncState
{
    InSync,
    Empty,
    Drifted,
    NoXlsx,

    /// <summary>
    /// A model's Excel contains process items or rows that do not map back to the Masterlist
    /// (structural validation failure). This is NOT a normal value drift — the file must not be
    /// imported until the offending entries are removed or the Masterlist is updated.
    /// </summary>
    Invalid,

    /// <summary>
    /// A manually-added Excel file that has no model JSON and is not a valid PFMEA workbook (missing
    /// the SMT / BE / Shipping sheets). Shown as a flagged row for awareness; cannot be built.
    /// </summary>
    NotImportable,

    /// <summary>
    /// A manually-added Excel that IS a valid PFMEA workbook but has no model JSON yet. It is NOT
    /// auto-imported — it is shown as "Importable" so the user can explicitly build it from the
    /// Masterlist (process items matched by Code; rows and cover taken from the Masterlist).
    /// </summary>
    Importable,

    /// <summary>
    /// A model the app was already showing has lost its JSON (data file) on disk while its Excel
    /// remains — flagged rather than silently rebuilt, so the deletion is visible.
    /// </summary>
    MissingData
}

public record FieldDiff(
    string Sheet,
    int RowIndex,
    string? ProcessItemCode,
    string? ProcessItemName,
    string FieldName,
    string? JsonValue,
    string? ExcelValue
);

public record FileDiff(
    string XlsxRelativePath,
    IReadOnlyList<FieldDiff> Mismatches
)
{
    public int Count => Mismatches.Count;
    public bool HasMismatches => Mismatches.Count > 0;
}

public record SyncReport(
    string Customer,
    SyncState State,
    IReadOnlyList<FileDiff> FileDiffs
)
{
    public int TotalMismatches => FileDiffs.Sum(f => f.Count);
    public bool HasMismatches => TotalMismatches > 0;
}

public enum SyncDirection
{
    Skip,
    UseJson,
    UseExcel
}

public record SyncDecision(
    string XlsxRelativePath,
    SyncDirection Direction
);
