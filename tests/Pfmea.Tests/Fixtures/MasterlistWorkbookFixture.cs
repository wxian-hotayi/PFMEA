using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;

namespace Pfmea.Tests.Fixtures;

/// <summary>
/// Builds a self-contained, deterministic PFMEA masterlist .xlsx for use in tests.
/// The workbook is structurally valid so ClosedXmlExcelReader can parse it without a real sample file.
/// </summary>
public static class MasterlistWorkbookFixture
{
    // The two process items baked into the fixture for every PFMEA sheet.
    public const string Item1Code = "P001";
    public const string Item1Name = "ItemAlpha";
    public const string Item2Code = "P002";
    public const string Item2Name = "ItemBeta";

    // Number of data rows per process item in the fixture.
    public const int RowsPerItem = 2;

    // Total process items per PFMEA sheet.
    public const int ItemsPerSheet = 2;

    /// <summary>
    /// Creates a valid Masterlist workbook at <paramref name="xlsxPath"/> and returns the path.
    /// The file is created from scratch using ClosedXML, so there is no dependency on any
    /// external sample file. The workbook always has:
    /// <list type="bullet">
    /// <item>"PFMEA (SMT)", "PFMEA (BE)", "PFMEA (Shipping)" — 2 process items × 2 rows each.</item>
    /// <item>"Cover" — a few Title/Value pairs starting at row 2.</item>
    /// </list>
    /// </summary>
    public static string Build(string xlsxPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(xlsxPath)!);

        using var wb = new XLWorkbook();

        // Create the Cover sheet.
        AddCoverSheet(wb);

        // Create each of the three PFMEA sheets.
        foreach (var category in new[] { SheetCategory.Smt, SheetCategory.Be, SheetCategory.Shipping })
            AddPfmeaSheet(wb, category);

        wb.SaveAs(xlsxPath);
        return xlsxPath;
    }

    // ---- private helpers ----

    private static void AddCoverSheet(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add("Cover");
        // Header on row 1 (optional, reader starts at row 2).
        ws.Cell(1, 1).Value = "Title";
        ws.Cell(1, 2).Value = "Value";
        // A few cover rows from row 2 onwards.
        ws.Cell(2, 1).Value = "Document Title";
        ws.Cell(2, 2).Value = "PFMEA Fixture";
        ws.Cell(3, 1).Value = "Revision";
        ws.Cell(3, 2).Value = "A";
        ws.Cell(4, 1).Value = "Customer";
        ws.Cell(4, 2).Value = "TEST";
    }

    private static void AddPfmeaSheet(XLWorkbook wb, SheetCategory category)
    {
        var sheetName = category.SheetName();
        var ws = wb.Worksheets.Add(sheetName);

        // Header rows 1-2: put a label in each column so the sheet is not empty at the top.
        for (int col = 1; col <= PfmeaColumns.All.Count; col++)
        {
            ws.Cell(PfmeaColumns.HeaderRow1, col).Value = $"H1C{col}";
            ws.Cell(PfmeaColumns.HeaderRow2, col).Value = $"H2C{col}";
        }

        // Write two process items starting at row 3.
        var items = new[]
        {
            (Code: Item1Code, Name: Item1Name),
            (Code: Item2Code, Name: Item2Name),
        };

        int dataRow = PfmeaColumns.FirstDataRow;
        foreach (var (code, name) in items)
        {
            for (int rowWithinItem = 0; rowWithinItem < RowsPerItem; rowWithinItem++)
            {
                foreach (var col in PfmeaColumns.All)
                {
                    string value = col.ExcelColumn switch
                    {
                        PfmeaColumns.TagColumn             => "General",
                        PfmeaColumns.ProcessItemCodeColumn => code,
                        PfmeaColumns.ProcessItemNameColumn => name,
                        _                                  => $"{col.Property}_{dataRow}"
                    };
                    ws.Cell(dataRow, col.ExcelColumn).Value = value;
                }
                dataRow++;
            }
        }
    }

    // ---- expected-value helpers (used by tests to cross-check against fixture data) ----

    /// <summary>Returns the deterministic cell value that the fixture writes for a given column
    /// and data row index (1-based row within the sheet's data region, i.e. 1=row3, 2=row4…).</summary>
    public static string ExpectedValue(PfmeaColumn col, int absoluteDataRow)
    {
        return col.ExcelColumn switch
        {
            PfmeaColumns.TagColumn             => "General",
            PfmeaColumns.ProcessItemCodeColumn => absoluteDataRow <= RowsPerItem ? Item1Code : Item2Code,
            PfmeaColumns.ProcessItemNameColumn => absoluteDataRow <= RowsPerItem ? Item1Name : Item2Name,
            _                                  => $"{col.Property}_{absoluteDataRow + PfmeaColumns.FirstDataRow - 1}"
        };
    }
}
