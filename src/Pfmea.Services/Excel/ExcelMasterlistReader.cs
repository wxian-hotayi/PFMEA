using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

/// <summary>
/// Reads the merged authoritative workbook at <c>{root}/Master_list/Master_excel/*.xlsx</c> directly and
/// projects it per customer (or, via <see cref="LoadAll"/>, every customer at once), WITHOUT activating
/// Phase-G merged storage.
///
/// Columns are resolved by HEADER NAME, not by fixed index. Anchors matched by header text (case/space/newline
/// insensitive): "Tag" -> ProcessItem.Customer / PfmeaRow.Customer; "Remark" -> PfmeaRow.Remark;
/// "Process Item Code" -> first canonical PFMEA field, the rest follow in canonical order at a constant offset.
/// The workbook has no General/Special column, so PfmeaRow.Tag is defaulted to "General" (structural slot only).
/// READ-ONLY seed/source: per-customer load seeds the existing JSON store once; ALL load is a read-only overview.
/// </summary>
public interface IExcelMasterlistReader
{
    bool Exists(string rootFolder);
    Result<IReadOnlyList<string>> ReadTags(string rootFolder);
    Result<PfmeaMasterList> LoadForTag(string rootFolder, string tag);
    Result<PfmeaMasterList> LoadAll(string rootFolder);
}

public sealed class ExcelMasterlistReader : IExcelMasterlistReader
{
    private const string MasterListFolderName = "Master_list";
    private const string MasterExcelFolderName = "Master_excel";
    private const int HeaderScanRows = 4;

    private const string TagHeader = "tag";
    private const string RemarkHeader = "remark";
    private const string CodeHeader = "process item code";

    private const string AllCustomersMarker = "ALL";

    private static readonly SheetCategory[] PfmeaCategories =
        { SheetCategory.Smt, SheetCategory.Be, SheetCategory.Shipping };

    public bool Exists(string rootFolder) => ResolveWorkbook(rootFolder) != null;

    public Result<IReadOnlyList<string>> ReadTags(string rootFolder)
    {
        var path = ResolveWorkbook(rootFolder);
        if (path == null)
            return Result<IReadOnlyList<string>>.Fail(ErrorCode.XlsxNotFound,
                "Masterlist workbook not found under Master_list/Master_excel.");
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var wb = new XLWorkbook(fs);

            var tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var category in PfmeaCategories)
            {
                if (!wb.Worksheets.TryGetWorksheet(category.SheetName(), out var ws)) continue;
                if (!TryResolveLayout(ws, out var layout) || layout.TagCol == 0) continue;
                int last = ws.LastRowUsed()?.RowNumber() ?? 0;
                for (int r = layout.DataStartRow; r <= last; r++)
                {
                    var customer = Cell(ws, r, layout.TagCol);
                    if (!string.IsNullOrWhiteSpace(customer)) tags.Add(customer);
                }
            }
            return Result<IReadOnlyList<string>>.Ok(tags.ToList());
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<string>>.Fail(ErrorCode.XlsxUnreadable, $"Failed to read tags: {ex.Message}");
        }
    }

    public Result<PfmeaMasterList> LoadForTag(string rootFolder, string tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return Result<PfmeaMasterList>.Fail(ErrorCode.ValidationFailed, "Tag (customer) is empty.");
        return Build(rootFolder, tag, tag);
    }

    public Result<PfmeaMasterList> LoadAll(string rootFolder) => Build(rootFolder, null, AllCustomersMarker);

    private static Result<PfmeaMasterList> Build(string rootFolder, string? tagFilter, string listCustomer)
    {
        var path = ResolveWorkbook(rootFolder);
        if (path == null)
            return Result<PfmeaMasterList>.Fail(ErrorCode.XlsxNotFound,
                "Masterlist workbook not found under Master_list/Master_excel.");
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var wb = new XLWorkbook(fs);

            var now = DateTimeOffset.UtcNow;
            var ml = new PfmeaMasterList
            {
                Customer = listCustomer,
                Cover = null,
                Metadata = new PfmeaMetadata
                {
                    CreatedAt = now,
                    LastModifiedAt = now,
                    LastSyncedAt = null,
                    LastSyncDirection = null,
                    LinkedXlsxRelativePath = null
                }
            };

            foreach (var category in PfmeaCategories)
            {
                var sheet = new PfmeaSheet();
                if (wb.Worksheets.TryGetWorksheet(category.SheetName(), out var ws))
                    ReadSheet(ws, tagFilter, sheet);
                ml.Sheets[SheetKey(category)] = sheet;
            }
            return Result<PfmeaMasterList>.Ok(ml);
        }
        catch (Exception ex)
        {
            return Result<PfmeaMasterList>.Fail(ErrorCode.XlsxUnreadable, $"Failed to read workbook: {ex.Message}");
        }
    }

    private static void ReadSheet(IXLWorksheet ws, string? tagFilter, PfmeaSheet sheet)
    {
        if (!TryResolveLayout(ws, out var layout)) return;

        int last = ws.LastRowUsed()?.RowNumber() ?? 0;
        var byKey = new Dictionary<string, ProcessItem>(StringComparer.Ordinal);
        for (int r = layout.DataStartRow; r <= last; r++)
        {
            var customer = layout.TagCol > 0 ? Cell(ws, r, layout.TagCol) : string.Empty;
            var code = Cell(ws, r, layout.CodeCol);
            if (customer.Length == 0 && code.Length == 0) continue;
            if (tagFilter != null && !string.Equals(customer, tagFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            var name = Cell(ws, r, layout.ColumnFor(PfmeaColumns.ProcessItemNameColumn));

            var row = new PfmeaRow
            {
                SourceRowIndex = r,
                Customer = customer,
                Remark = layout.RemarkCol > 0 ? CellOrNull(ws, r, layout.RemarkCol) : null
            };
            foreach (var pc in PfmeaColumns.All)
                pc.Set(row, pc.ExcelColumn == PfmeaColumns.TagColumn
                    ? "General"
                    : CellOrNull(ws, r, layout.ColumnFor(pc.ExcelColumn)));

            var key = customer + "|" + code;
            if (!byKey.TryGetValue(key, out var item))
            {
                item = new ProcessItem { Customer = customer, Code = code, Name = name };
                byKey[key] = item;
                sheet.ProcessItems.Add(item);
            }
            item.Rows.Add(row);
        }
    }

    private readonly struct SheetLayout
    {
        public int DataStartRow { get; init; }
        public int TagCol { get; init; }
        public int RemarkCol { get; init; }
        public int CodeCol { get; init; }

        public int ColumnFor(int canonicalExcelColumn) =>
            canonicalExcelColumn + (CodeCol - PfmeaColumns.ProcessItemCodeColumn);
    }

    private static bool TryResolveLayout(IXLWorksheet ws, out SheetLayout layout)
    {
        layout = default;
        int lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        int lastRow = Math.Min(ws.LastRowUsed()?.RowNumber() ?? 0, HeaderScanRows);
        for (int r = 1; r <= lastRow; r++)
        {
            int tagCol = 0, remarkCol = 0, codeCol = 0;
            for (int c = 1; c <= lastCol; c++)
            {
                var h = Norm(Cell(ws, r, c));
                if (h.Length == 0) continue;
                if (codeCol == 0 && h == CodeHeader) codeCol = c;
                else if (tagCol == 0 && h == TagHeader) tagCol = c;
                else if (remarkCol == 0 && h == RemarkHeader) remarkCol = c;
            }
            if (codeCol != 0)
            {
                layout = new SheetLayout { DataStartRow = r + 1, TagCol = tagCol, RemarkCol = remarkCol, CodeCol = codeCol };
                return true;
            }
        }
        return false;
    }

    private static string SheetKey(SheetCategory category) => category switch
    {
        SheetCategory.Smt => "SMT",
        SheetCategory.Be => "BE",
        SheetCategory.Shipping => "Shipping",
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    private static string? ResolveWorkbook(string rootFolder)
    {
        if (string.IsNullOrWhiteSpace(rootFolder)) return null;
        var folder = Path.Combine(rootFolder, MasterListFolderName, MasterExcelFolderName);
        if (!Directory.Exists(folder)) return null;
        return Directory.EnumerateFiles(folder, "*.xlsx", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).StartsWith("~$"))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string Norm(string s) =>
        string.Join(' ', s.Replace('\n', ' ').Replace('\r', ' ')
                          .Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static string Cell(IXLWorksheet ws, int r, int c) => ws.Cell(r, c).GetString().Trim();

    private static string? CellOrNull(IXLWorksheet ws, int r, int c)
    {
        var v = Cell(ws, r, c);
        return v.Length == 0 ? null : v;
    }
}
