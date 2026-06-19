using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

/// <summary>Per-line counts + any non-fatal warnings from an ingest run.</summary>
public sealed class IngestSummary
{
    public Dictionary<string, int> PfmeaRowsByLine { get; } = new();
    public Dictionary<string, int> CpRowsByLine { get; } = new();
    public List<string> Customers { get; set; } = new();
    public List<string> Warnings { get; } = new();
    public int TotalPfmeaRows => PfmeaRowsByLine.Values.Sum();
    public int TotalCpRows => CpRowsByLine.Values.Sum();
}

/// <summary>
/// Phase-G REBASELINE ingest: the authoritative merged workbook (<c>PPAP/MasterList/Masterlist.xlsx</c>) is
/// the SINGLE source of truth, so this reads it and writes the SINGLE <c>Master_json/Masterlist.json</c> (Excel → JSON).
/// It replaces the obsolete 4-JSON merge migrator for the masterlist. The write is one atomic whole-file save.
/// Layouts (verified, sheet-name driven — counts never hardcoded):
///  - <b>PFMEA</b> "PFMEA (SMT|BE|Shipping)": 2 header rows, data from row 3, 36 cols. Col A = Customer,
///    col B = Remark (empty in the source → ignored), cols C.. = the legacy 35-col PFMEA fields shifted +1
///    (legacy col N ⇒ workbook col N+1). The workbook carries NO General/Special Tag, so Tag is defaulted to
///    "General" (user decision: every file follows the workbook). Rows group into process items by
///    (Customer, Code) so customers stay separate even when Codes overlap across customers.
///  - <b>CP</b> "CP (SMT|BE|Shipping)": 3 header rows, data from row 4, 16-col Control-Plan schema. Col A =
///    customer-scope ("General"/"M,M1"). Captured verbatim into CP_*.json (deferred CP module).
///  - <b>PF</b>: empty placeholders.
/// </summary>
public sealed class MasterlistWorkbookIngest
{
    private const int PfmeaWorkbookColumns = 36; // 35 legacy fields + the Customer in col A
    private const int CpFirstDataRow = 4;        // CP has a 3-row header (row 3 = sub-labels)
    private const int CpColumns = 16;

    private readonly PathContext _ctx;
    private readonly MergedMasterlistStore _store;
    private PPAPStoragePaths P => _ctx.Ppap;

    public MasterlistWorkbookIngest(PathContext ctx)
    {
        _ctx = ctx;
        _store = new MergedMasterlistStore(ctx);
    }

    /// <summary>Workbook sheet name for a (docType, line), e.g. "PFMEA (Shipping)", "CP (SMT)".</summary>
    public static string SheetName(DocType docType, MasterLine line) =>
        $"{PPAPStoragePaths.FileToken(docType)} ({PPAPStoragePaths.SheetKey(line)})";

    /// <summary>Ingests from the canonical source workbook location: <c>Master_list/Master_excel/Masterlist.xlsx</c>.
    /// This is the standard entry point — the source workbook lives inside <c>Master_list/</c>; there is no
    /// separate top-level <c>MasterList/</c> folder in the storage layout.</summary>
    public IngestSummary Run() => Run(P.MasterExcelPath);

    /// <summary>Reads the workbook and writes all 9 Master_json cells + Cover.json + Metadata.json.
    /// Does NOT seed a revision/audit or set the storage-version sentinel — the caller decides those.</summary>
    public IngestSummary Run(string workbookPath)
    {
        if (!File.Exists(workbookPath))
            throw new FileNotFoundException("Authoritative masterlist workbook not found.", workbookPath);

        var summary = new IngestSummary();

        // Snapshot the bytes so the read succeeds even while the workbook is open in Excel.
        byte[] bytes;
        using (var fs = new FileStream(workbookPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var ms = new MemoryStream()) { fs.CopyTo(ms); bytes = ms.ToArray(); }
        using var input = new MemoryStream(bytes, writable: false);
        using var wb = new XLWorkbook(input);

        var customers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var file = new MergedMasterlistSnapshot();

        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);

            var pfmea = ReadPfmea(wb, SheetName(DocType.Pfmea, line), customers, summary);
            file.Pfmea[key] = pfmea;
            summary.PfmeaRowsByLine[PPAPStoragePaths.FileToken(line)] = pfmea.ProcessItems.Sum(p => p.Rows.Count);

            var cp = ReadCp(wb, SheetName(DocType.Cp, line), summary);
            file.Cp[key] = cp;
            summary.CpRowsByLine[PPAPStoragePaths.FileToken(line)] = cp.Rows.Count;

            file.Pf[key] = new CpSheet(); // PF placeholder (empty)
        }

        summary.Customers = customers.ToList();

        // Metadata lives inside the single file (no Cover — decision: cover not stored).
        file.Metadata = new MergedMetadata
        {
            CreatedAt = DateTimeOffset.UtcNow,
            LastModifiedAt = DateTimeOffset.UtcNow,
            LastSyncedAt = DateTimeOffset.UtcNow,
            LastSyncDirection = "ingest (Excel -> JSON)",
            MergedCustomers = summary.Customers,
        };

        // One atomic whole-file write of Master_json/Masterlist.json.
        _store.SaveWhole(file);

        return summary;
    }

    private static PfmeaSheet ReadPfmea(XLWorkbook wb, string sheetName, ISet<string> customers, IngestSummary summary)
    {
        var sheet = new PfmeaSheet();
        if (!wb.Worksheets.TryGetWorksheet(sheetName, out var ws))
        {
            summary.Warnings.Add($"PFMEA sheet '{sheetName}' not found — wrote empty cell.");
            return sheet;
        }

        int last = ws.LastRowUsed()?.RowNumber() ?? 0;
        var index = new Dictionary<string, ProcessItem>(StringComparer.Ordinal); // key: customercode

        for (int r = PfmeaColumns.FirstDataRow; r <= last; r++)
        {
            if (RowBlank(ws, r, PfmeaWorkbookColumns)) continue;

            var customer = Cell(ws, r, 1); // col A = Customer (header mislabeled "Tag")
            if (string.IsNullOrWhiteSpace(customer))
            {
                summary.Warnings.Add($"{sheetName} row {r}: blank customer — row skipped.");
                continue;
            }
            customers.Add(customer);

            var code = Cell(ws, r, 3); // legacy ProcessItemCode (col 2) -> workbook col 3
            var name = Cell(ws, r, 4); // legacy ProcessItemName (col 3) -> workbook col 4

            var row = new PfmeaRow { SourceRowIndex = r, Customer = customer };
            foreach (var pc in PfmeaColumns.All)
                pc.Set(row, pc.ExcelColumn == PfmeaColumns.TagColumn
                    ? "General"                                  // no Tag in the workbook -> canonical default
                    : Cell(ws, r, pc.ExcelColumn + 1));          // legacy col N -> workbook col N+1

            var key = customer + "|" + code;
            if (!index.TryGetValue(key, out var item))
            {
                item = new ProcessItem { Customer = customer, Code = code, Name = name };
                index[key] = item;
                sheet.ProcessItems.Add(item);
            }
            item.Rows.Add(row);
        }
        return sheet;
    }

    private static CpSheet ReadCp(XLWorkbook wb, string sheetName, IngestSummary summary)
    {
        var cp = new CpSheet();
        if (!wb.Worksheets.TryGetWorksheet(sheetName, out var ws))
        {
            summary.Warnings.Add($"CP sheet '{sheetName}' not found — wrote empty cell.");
            return cp;
        }

        int last = ws.LastRowUsed()?.RowNumber() ?? 0;
        for (int r = CpFirstDataRow; r <= last; r++)
        {
            if (RowBlank(ws, r, CpColumns)) continue;
            cp.Rows.Add(new CpRow
            {
                SourceRowIndex = r,
                Customer = Cell(ws, r, 1),
                Remark = Cell(ws, r, 2),
                ProcessItemCode = Cell(ws, r, 3),
                ProcessItem = Cell(ws, r, 4),
                ProcessStep = Cell(ws, r, 5),
                Machine = Cell(ws, r, 6),
                CharacteristicProduct = Cell(ws, r, 7),
                CharacteristicProcess = Cell(ws, r, 8),
                SpecialCharClass = Cell(ws, r, 9),
                MethodSpecification = Cell(ws, r, 10),
                EvaluationTechnique = Cell(ws, r, 11),
                SampleSize = Cell(ws, r, 12),
                SampleFrequency = Cell(ws, r, 13),
                ControlMethod = Cell(ws, r, 14),
                ResponsibleParty = Cell(ws, r, 15),
                ReactionPlan = Cell(ws, r, 16),
            });
        }
        return cp;
    }

    private static string Cell(IXLWorksheet ws, int r, int c) => ws.Cell(r, c).GetString().Trim();

    private static bool RowBlank(IXLWorksheet ws, int r, int cols)
    {
        for (int c = 1; c <= cols; c++)
            if (Cell(ws, r, c).Length > 0) return false;
        return true;
    }
}
