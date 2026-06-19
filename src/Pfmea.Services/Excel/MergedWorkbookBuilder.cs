using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

/// <summary>
/// Builds and populates the Phase-G merged <c>Master_list.xlsx</c> (the deliverable mirror of the merged
/// JSON store). The workbook has the 9 doctype×line sheets named <c>{DOCTYPE}_{LINE}</c> (e.g. PFMEA_SMT,
/// CP_BE, PF_SHIPPING) plus the Cover sheet, and a new <b>Customer</b> column inserted at <b>col A</b> —
/// every existing PFMEA column shifts one to the right (B..AJ, 36 total).
/// <para>
/// ClosedXML cannot author header rows from scratch, so <see cref="GenerateTemplate"/> derives the template
/// from an existing single-customer workbook (it owns the column headers/styles): it renames the 3 PFMEA
/// sheets to the new names, inserts the Customer column, clears the data rows, and adds the 6 empty CP/PF
/// placeholder sheets. <see cref="WriteMerged"/> then writes the union rows (each tagged with its Customer)
/// into the PFMEA sheets. This is a PARALLEL path to <see cref="ClosedXmlExcelWriter"/> (35-col, single
/// customer), which stays unchanged for legacy/model writes.
/// </para>
/// </summary>
public sealed class MergedWorkbookBuilder
{
    /// <summary>1-based position of the inserted Customer column.</summary>
    public const int CustomerColumn = 1;
    /// <summary>Total columns in a merged PFMEA sheet (Customer + the 35 existing).</summary>
    public static int MergedTotalColumns => PfmeaColumns.TotalColumns + 1;

    /// <summary>Worksheet name for a (docType,line) cell, e.g. "PFMEA_SMT" — matches the JSON cell file token.</summary>
    public static string SheetName(DocType docType, MasterLine line) =>
        $"{PPAPStoragePaths.FileToken(docType)}_{PPAPStoragePaths.FileToken(line)}";

    /// <summary>
    /// Generates the 9-sheet, 36-column merged template at <paramref name="targetXlsxPath"/> from an
    /// existing single-customer workbook at <paramref name="sourceXlsxPath"/> (which supplies the PFMEA
    /// headers/styles). Idempotent in effect (always writes a fresh target). The target's PFMEA sheets have
    /// a "Customer" header at col A and NO data rows; CP/PF sheets are empty placeholders.
    /// </summary>
    public Result GenerateTemplate(string sourceXlsxPath, string targetXlsxPath)
    {
        if (!File.Exists(sourceXlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound, $"Source template workbook not found: {sourceXlsxPath}");

        try
        {
            var sourceBytes = FileRetry.Get(() => File.ReadAllBytes(sourceXlsxPath));
            byte[] resultBytes;
            using (var inputMs = new MemoryStream(sourceBytes, writable: false))
            using (var outputMs = new MemoryStream())
            {
                using (var wb = new XLWorkbook(inputMs))
                {
                    // 1) Rename the 3 source PFMEA sheets to the new names + insert the Customer column.
                    foreach (var line in PPAPStoragePaths.AllLines)
                    {
                        var category = CategoryFor(line);
                        var sourceName = category.SheetName(); // e.g. "PFMEA (SMT)"
                        if (!wb.Worksheets.TryGetWorksheet(sourceName, out var ws))
                            return Result.Fail(ErrorCode.XlsxUnreadable,
                                $"Source workbook is missing the '{sourceName}' sheet.");

                        PrepareCustomerColumn(ws);
                        ClearDataRows(ws);
                        ws.Name = SheetName(DocType.Pfmea, line);
                    }

                    // 2) Add the 6 empty CP/PF placeholder sheets (Customer header only; columns deferred).
                    foreach (var docType in new[] { DocType.Cp, DocType.Pf })
                        foreach (var line in PPAPStoragePaths.AllLines)
                        {
                            var name = SheetName(docType, line);
                            if (wb.Worksheets.TryGetWorksheet(name, out _)) continue;
                            var ws = wb.Worksheets.Add(name);
                            ws.Cell(PfmeaColumns.HeaderRow1, CustomerColumn).Value = "Customer";
                            ws.Cell(PfmeaColumns.HeaderRow2, CustomerColumn).Value = "Customer";
                        }

                    wb.SaveAs(outputMs);
                }
                resultBytes = outputMs.ToArray();
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetXlsxPath)!);
            FileRetry.Do(() => File.WriteAllBytes(targetXlsxPath, resultBytes), retryUnauthorized: true);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Failed to generate merged template: {ex.Message}");
        }
    }

    /// <summary>
    /// Writes the merged PFMEA data into an existing merged workbook: each line sheet gets the union of all
    /// customers' rows (in the cell's existing order — the migrator blocks them by customer), with the
    /// Customer column populated. CP/PF sheets are left untouched (empty placeholders).
    /// </summary>
    public Result WriteMerged(string xlsxPath, IReadOnlyDictionary<MasterLine, PfmeaSheet> pfmeaByLine)
    {
        if (!File.Exists(xlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound, $"Merged workbook must exist (run GenerateTemplate first): {xlsxPath}");

        try
        {
            var sourceBytes = FileRetry.Get(() => File.ReadAllBytes(xlsxPath));
            byte[] resultBytes;
            using (var inputMs = new MemoryStream(sourceBytes, writable: false))
            using (var outputMs = new MemoryStream())
            {
                using (var wb = new XLWorkbook(inputMs))
                {
                    foreach (var line in PPAPStoragePaths.AllLines)
                    {
                        var name = SheetName(DocType.Pfmea, line);
                        if (!wb.Worksheets.TryGetWorksheet(name, out var ws)) continue;
                        if (!pfmeaByLine.TryGetValue(line, out var sheet)) sheet = new PfmeaSheet();
                        WriteMergedSheet(ws, sheet);
                    }
                    wb.SaveAs(outputMs);
                }
                resultBytes = outputMs.ToArray();
            }

            FileRetry.Do(() => File.WriteAllBytes(xlsxPath, resultBytes), retryUnauthorized: true);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Failed to write merged workbook: {ex.Message}");
        }
    }

    private static SheetCategory CategoryFor(MasterLine line) => line switch
    {
        MasterLine.Smt => SheetCategory.Smt,
        MasterLine.Be => SheetCategory.Be,
        MasterLine.Shipping => SheetCategory.Shipping,
        _ => throw new ArgumentOutOfRangeException(nameof(line))
    };

    /// <summary>Inserts a blank column before col A (shifting the 35 PFMEA headers to B..AJ with their
    /// styles) and labels the new col A "Customer" on both header rows.</summary>
    private static void PrepareCustomerColumn(IXLWorksheet ws)
    {
        ws.Column(1).InsertColumnsBefore(1);
        ws.Cell(PfmeaColumns.HeaderRow1, CustomerColumn).Value = "Customer";
        ws.Cell(PfmeaColumns.HeaderRow2, CustomerColumn).Value = "Customer";
    }

    private static void ClearDataRows(IXLWorksheet ws)
    {
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? (PfmeaColumns.FirstDataRow - 1);
        if (lastRow >= PfmeaColumns.FirstDataRow)
            ws.Range(PfmeaColumns.FirstDataRow, 1, lastRow, MergedTotalColumns).Clear(XLClearOptions.All);
    }

    private static void WriteMergedSheet(IXLWorksheet ws, PfmeaSheet sheet)
    {
        var originalLastRow = ws.LastRowUsed()?.RowNumber() ?? (PfmeaColumns.FirstDataRow - 1);

        // Capture the data-row appearance from the first data row so new rows match it.
        var templateStyles = new IXLStyle[MergedTotalColumns + 1];
        for (int col = 1; col <= MergedTotalColumns; col++)
            templateStyles[col] = ws.Cell(PfmeaColumns.FirstDataRow, col).Style;
        var templateRowHeight = ws.Row(PfmeaColumns.FirstDataRow).Height;

        if (originalLastRow >= PfmeaColumns.FirstDataRow)
            ws.Range(PfmeaColumns.FirstDataRow, 1, originalLastRow, MergedTotalColumns).Clear(XLClearOptions.Contents);

        int r = PfmeaColumns.FirstDataRow;
        foreach (var item in sheet.ProcessItems)
            foreach (var row in item.Rows)
            {
                var isNewRow = r > originalLastRow;
                WriteMergedRow(ws, r, row, item, templateStyles, templateRowHeight, isNewRow);
                r++;
            }

        var lastWrittenRow = r - 1;
        if (originalLastRow > lastWrittenRow)
        {
            var trailingStart = Math.Max(PfmeaColumns.FirstDataRow, lastWrittenRow + 1);
            ws.Range(trailingStart, 1, originalLastRow, MergedTotalColumns).Clear(XLClearOptions.All);
        }
    }

    private static void WriteMergedRow(
        IXLWorksheet ws, int r, PfmeaRow row, ProcessItem item,
        IXLStyle[] templateStyles, double templateRowHeight, bool isNewRow)
    {
        void Set(int col, string? value)
        {
            var cell = ws.Cell(r, col);
            if (value != null) cell.Value = value;
            if (isNewRow && templateStyles[col] != null) cell.Style = templateStyles[col];
        }

        // Customer at col 1 (falls back to the owning item's customer, mirroring the Code/Name fallbacks).
        Set(CustomerColumn, string.IsNullOrWhiteSpace(row.Customer) ? item.Customer : row.Customer);

        // The 35 PFMEA columns shift one to the right: workbook col = schema ExcelColumn + 1.
        foreach (var col in PfmeaColumns.All)
        {
            var value = col.Get(row);
            value = col.ExcelColumn switch
            {
                PfmeaColumns.TagColumn => string.IsNullOrWhiteSpace(value) ? "General" : value,
                PfmeaColumns.ProcessItemCodeColumn => value ?? item.Code,
                PfmeaColumns.ProcessItemNameColumn => value ?? item.Name,
                _ => value
            };
            Set(col.ExcelColumn + 1, value);
        }

        if (isNewRow && templateRowHeight > 0)
            ws.Row(r).Height = templateRowHeight;
    }
}
