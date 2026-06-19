using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

/// <summary>
/// Builds the model-deliverable Excel TEMPLATE for merged mode (G3).
///
/// The per-customer 35-col masterlist workbooks no longer exist (they were merged into the single
/// authoritative <c>Master_list/Master_excel/Masterlist.xlsx</c>). So the model template is DERIVED from that
/// one workbook: keep only the 3 PFMEA sheets and drop the merged-only "Remark" column (B) so the layout
/// matches the legacy 35-col model format the writer expects (col A "Tag", col B "Process Item Code", …).
/// The merged workbook's data rows are left in place; <see cref="ClosedXmlExcelWriter"/> clears them and
/// fills the model's own rows, so no merged data is ever carried into a model.
///
/// Output goes to a temp file (never under <c>PPAP/</c>, so the clean Master_list tree gains no clutter).
/// Returns "" when the merged workbook is absent (caller treats that as "template not found", unchanged).
/// </summary>
public static class ModelTemplateBuilder
{
    private const string TempFileName = "pfmea_model_template.xlsx";

    public static string FromMergedMaster(PPAPStoragePaths ppap)
    {
        var master = ppap.MasterExcelPath;
        if (!File.Exists(master)) return string.Empty;

        // The 3 PFMEA sheet names ("PFMEA (SMT)" etc.) — everything else (CP/PF) is dropped from the template.
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, category) in PfmeaSheets.Categories) keep.Add(category.SheetName());

        var outPath = Path.Combine(Path.GetTempPath(), TempFileName);
        var sourceBytes = FileRetry.Get(() => File.ReadAllBytes(master));

        byte[] resultBytes;
        using (var inMs = new MemoryStream(sourceBytes, writable: false))
        using (var outMs = new MemoryStream())
        {
            using (var wb = new XLWorkbook(inMs))
            {
                foreach (var ws in wb.Worksheets.Where(w => !keep.Contains(w.Name)).ToList())
                    ws.Delete();

                // Merged PFMEA layout is 36-col: Customer(A), Remark(B), then the 35-col legacy fields from C.
                // Removing the merged-only Remark column (B) yields the legacy 35-col layout the model writer
                // targets (col A header is already "Tag"). Only a 36-col sheet is transformed; a 35-col sheet
                // (already legacy-shaped) is left untouched.
                foreach (var ws in wb.Worksheets)
                {
                    var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
                    if (lastCol == PfmeaColumns.TotalColumns + 1)
                        ws.Column(2).Delete(); // remove merged "Remark" column (B)
                }

                wb.SaveAs(outMs);
            }
            resultBytes = outMs.ToArray();
        }

        FileRetry.Do(() => File.WriteAllBytes(outPath, resultBytes), retryUnauthorized: true);
        return outPath;
    }
}
