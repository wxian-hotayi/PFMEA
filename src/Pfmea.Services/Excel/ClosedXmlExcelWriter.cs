using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

public sealed class ClosedXmlExcelWriter : IExcelWriter
{
    public Result Write(PfmeaMasterList masterList, string xlsxPath)
    {
        if (!File.Exists(xlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound, $"Target xlsx must exist (header rows are preserved): {xlsxPath}");

        try
        {
            var sourceBytes = FileRetry.Get(() => File.ReadAllBytes(xlsxPath));

            byte[] resultBytes;
            using (var inputMs = new MemoryStream(sourceBytes, writable: false))
            using (var outputMs = new MemoryStream())
            {
                using (var wb = new XLWorkbook(inputMs))
                {
                    foreach (var (categoryKey, category) in PfmeaSheets.Categories)
                    {
                        var sheetName = category.SheetName();
                        if (!wb.Worksheets.TryGetWorksheet(sheetName, out var ws)) continue;
                        WriteSheet(ws, masterList.Sheets[categoryKey]);
                    }

                    if (masterList.Cover != null && wb.Worksheets.TryGetWorksheet("Cover", out var coverWs))
                    {
                        WriteCover(coverWs, masterList.Cover);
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
            return Result.Fail(ErrorCode.WriteFailed, $"Failed to write xlsx: {ex.Message}");
        }
    }

    public bool IsLocked(string xlsxPath)
    {
        if (!File.Exists(xlsxPath)) return false;
        try
        {
            using var fs = new FileStream(xlsxPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void WriteSheet(IXLWorksheet ws, PfmeaSheet sheet)
    {
        var originalLastRow = ws.LastRowUsed()?.RowNumber() ?? PfmeaColumns.FirstDataRow - 1;

        // Capture the canonical data-row appearance from the first data row so new rows match it.
        var templateStyles = new IXLStyle[PfmeaColumns.TotalColumns + 1];
        for (int col = 1; col <= PfmeaColumns.TotalColumns; col++)
            templateStyles[col] = ws.Cell(PfmeaColumns.FirstDataRow, col).Style;
        var templateRowHeight = ws.Row(PfmeaColumns.FirstDataRow).Height;

        if (originalLastRow >= PfmeaColumns.FirstDataRow)
        {
            var range = ws.Range(
                PfmeaColumns.FirstDataRow, 1,
                originalLastRow, PfmeaColumns.TotalColumns);
            range.Clear(XLClearOptions.Contents);
        }

        int r = PfmeaColumns.FirstDataRow;
        foreach (var item in sheet.ProcessItems)
        {
            foreach (var row in item.Rows)
            {
                var isNewRow = r > originalLastRow;
                WriteRow(ws, r, row, item, templateStyles, templateRowHeight, isNewRow);
                r++;
            }
        }

        var lastWrittenRow = r - 1;
        if (originalLastRow > lastWrittenRow)
        {
            var trailingStart = Math.Max(PfmeaColumns.FirstDataRow, lastWrittenRow + 1);
            var trailing = ws.Range(
                trailingStart, 1,
                originalLastRow, PfmeaColumns.TotalColumns);
            trailing.Clear(XLClearOptions.All);
        }
    }

    private static void WriteRow(
        IXLWorksheet ws, int r, PfmeaRow row, ProcessItem item,
        IXLStyle[] templateStyles, double templateRowHeight, bool isNewRow)
    {
        void Set(int col, string? value)
        {
            var cell = ws.Cell(r, col);
            if (value != null) cell.Value = value;
            if (isNewRow && templateStyles[col] != null) cell.Style = templateStyles[col];
        }

        foreach (var col in PfmeaColumns.All)
        {
            var value = col.Get(row);
            // Three columns carry per-row fallbacks: a blank Tag is "General", and a row that
            // inherited a blank code/name gets the owning process item's code/name on write.
            value = col.ExcelColumn switch
            {
                PfmeaColumns.TagColumn             => string.IsNullOrWhiteSpace(value) ? "General" : value,
                PfmeaColumns.ProcessItemCodeColumn => value ?? item.Code,
                PfmeaColumns.ProcessItemNameColumn => value ?? item.Name,
                _                                  => value
            };
            Set(col.ExcelColumn, value);
        }

        if (isNewRow && templateRowHeight > 0)
            ws.Row(r).Height = templateRowHeight;
    }

    private const int CoverFirstRow = 2;
    private const int CoverMaxRow   = 200;

    private static void WriteCover(IXLWorksheet ws, PfmeaCoverInfo cover)
    {
        var templateStyleA = ws.Cell($"A{CoverFirstRow}").Style;
        var templateStyleB = ws.Cell($"B{CoverFirstRow}").Style;

        int lastWrittenRow = CoverFirstRow - 1;
        int r = CoverFirstRow;
        foreach (var field in cover.Fields)
        {
            if (r > CoverMaxRow) break;
            var cellA = ws.Cell($"A{r}");
            var cellB = ws.Cell($"B{r}");
            cellA.Value = field.Title ?? string.Empty;
            cellB.Value = field.Value ?? string.Empty;
            cellA.Style = templateStyleA;
            cellB.Style = templateStyleB;
            lastWrittenRow = r;
            r++;
        }

        for (int clearRow = lastWrittenRow + 1; clearRow <= CoverMaxRow; clearRow++)
        {
            var a = ws.Cell($"A{clearRow}");
            var b = ws.Cell($"B{clearRow}");
            if (a.IsEmpty(XLCellsUsedOptions.All) && b.IsEmpty(XLCellsUsedOptions.All)) break;
            a.Clear(XLClearOptions.All);
            b.Clear(XLClearOptions.All);
        }
    }
}
