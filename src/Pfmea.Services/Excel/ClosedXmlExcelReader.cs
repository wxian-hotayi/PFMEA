using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

public sealed class ClosedXmlExcelReader : IExcelReader
{
    private static readonly Regex ExternalReferenceRegex =
        new(@"^\s*Refer to (PE-FM-[A-Z0-9\-]+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public Result<PfmeaMasterList> Read(string xlsxPath, string customer)
    {
        if (!File.Exists(xlsxPath))
            return Result<PfmeaMasterList>.Fail(ErrorCode.XlsxNotFound, $"xlsx file not found: {xlsxPath}");

        try
        {
            // Shared read access so loading succeeds even while the workbook is open in Excel.
            using var fs = new FileStream(xlsxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var wb = new XLWorkbook(fs);
            var now = DateTimeOffset.UtcNow;
            var masterList = new PfmeaMasterList
            {
                Customer = customer,
                Cover = ReadCover(wb),
                Metadata = new PfmeaMetadata
                {
                    CreatedAt = now,
                    LastModifiedAt = now,
                    LastSyncedAt = null,
                    LastSyncDirection = null
                }
            };

            foreach (var (categoryKey, category) in PfmeaSheets.Categories)
            {
                var sheetName = category.SheetName();
                if (wb.Worksheets.TryGetWorksheet(sheetName, out var ws))
                {
                    masterList.Sheets[categoryKey] = ReadSheet(ws);
                }
                else
                {
                    masterList.Sheets[categoryKey] = new PfmeaSheet();
                }
            }

            return Result<PfmeaMasterList>.Ok(masterList);
        }
        catch (Exception ex)
        {
            return Result<PfmeaMasterList>.Fail(ErrorCode.XlsxUnreadable, $"Failed to read xlsx: {ex.Message}");
        }
    }

    public Result<Dictionary<string, List<string?>>> ReadHeaderColors(string xlsxPath)
    {
        if (!File.Exists(xlsxPath))
            return Result<Dictionary<string, List<string?>>>.Fail(ErrorCode.XlsxNotFound, $"xlsx file not found: {xlsxPath}");

        try
        {
            var result = new Dictionary<string, List<string?>>();

            using var fs = new FileStream(xlsxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var wb = new XLWorkbook(fs);

            foreach (var (categoryKey, category) in PfmeaSheets.Categories)
            {
                if (!wb.Worksheets.TryGetWorksheet(category.SheetName(), out var ws)) continue;

                var colors = new List<string?>(PfmeaColumns.TotalColumns);
                for (int c = 1; c <= PfmeaColumns.TotalColumns; c++)
                    colors.Add(GetHeaderColorHex(ws, c, wb.Theme));

                result[categoryKey] = colors;
            }

            return Result<Dictionary<string, List<string?>>>.Ok(result);
        }
        catch (Exception ex)
        {
            return Result<Dictionary<string, List<string?>>>.Fail(ErrorCode.XlsxUnreadable, $"Failed to read header colours: {ex.Message}");
        }
    }

    public bool IsPfmeaWorkbook(string xlsxPath)
    {
        if (!File.Exists(xlsxPath)) return false;
        try
        {
            using var fs = new FileStream(xlsxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var wb = new XLWorkbook(fs);
            // A model/masterlist workbook always carries the three PFMEA worksheets.
            foreach (var category in new[] { SheetCategory.Smt, SheetCategory.Be, SheetCategory.Shipping })
            {
                if (!wb.Worksheets.TryGetWorksheet(category.SheetName(), out _))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetHeaderColorHex(IXLWorksheet ws, int col, IXLTheme theme)
    {
        // The per-column colour band lives in the column-header row (row 2); fall back to the
        // section-header row (row 1) when row 2 has no fill of its own.
        foreach (var row in new[] { PfmeaColumns.HeaderRow2, PfmeaColumns.HeaderRow1 })
        {
            var hex = CellFillHex(ws, row, col, theme);
            if (hex != null) return hex;
        }
        return null;
    }

    private static string? CellFillHex(IXLWorksheet ws, int row, int col, IXLTheme theme)
    {
        var cell = ws.Cell(row, col);
        if (cell.IsMerged())
            cell = cell.MergedRange().FirstCell();

        var fill = cell.Style.Fill;
        if (fill.PatternType == XLFillPatternValues.None) return null;

        var bg = fill.BackgroundColor;
        if (bg == null) return null;

        System.Drawing.Color rgb;
        switch (bg.ColorType)
        {
            case XLColorType.Color:
                rgb = bg.Color;
                break;
            case XLColorType.Theme:
                rgb = ApplyTint(ResolveThemeRgb(theme, bg.ThemeColor), bg.ThemeTint);
                break;
            case XLColorType.Indexed:
                try { rgb = bg.Color; } catch { return null; }
                break;
            default:
                return null;
        }

        if (rgb.A == 0) return null;
        if (rgb.R == 255 && rgb.G == 255 && rgb.B == 255) return null; // plain white = no group colour
        return $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
    }

    private static System.Drawing.Color ResolveThemeRgb(IXLTheme theme, XLThemeColor tc)
    {
        var xc = tc switch
        {
            XLThemeColor.Background1        => theme.Background1,
            XLThemeColor.Text1             => theme.Text1,
            XLThemeColor.Background2        => theme.Background2,
            XLThemeColor.Text2             => theme.Text2,
            XLThemeColor.Accent1           => theme.Accent1,
            XLThemeColor.Accent2           => theme.Accent2,
            XLThemeColor.Accent3           => theme.Accent3,
            XLThemeColor.Accent4           => theme.Accent4,
            XLThemeColor.Accent5           => theme.Accent5,
            XLThemeColor.Accent6           => theme.Accent6,
            XLThemeColor.Hyperlink         => theme.Hyperlink,
            XLThemeColor.FollowedHyperlink => theme.FollowedHyperlink,
            _                              => theme.Background1
        };
        return xc.Color;
    }

    // Applies the OOXML theme tint to a base colour (works on HSL luminance).
    private static System.Drawing.Color ApplyTint(System.Drawing.Color c, double tint)
    {
        if (Math.Abs(tint) < 0.0001) return c;

        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double h = 0, s, l = (max + min) / 2.0;
        double delta = max - min;

        if (delta == 0) { s = 0; }
        else
        {
            s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
            if (max == r)      h = (g - b) / delta + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / delta + 2;
            else               h = (r - g) / delta + 4;
            h /= 6.0;
        }

        l = tint < 0 ? l * (1.0 + tint) : l * (1.0 - tint) + tint;
        l = Math.Clamp(l, 0.0, 1.0);

        double r2, g2, b2;
        if (s == 0) { r2 = g2 = b2 = l; }
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r2 = HueToRgb(p, q, h + 1.0 / 3.0);
            g2 = HueToRgb(p, q, h);
            b2 = HueToRgb(p, q, h - 1.0 / 3.0);
        }

        return System.Drawing.Color.FromArgb(
            255,
            (int)Math.Round(r2 * 255),
            (int)Math.Round(g2 * 255),
            (int)Math.Round(b2 * 255));
    }

    private static double HueToRgb(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6.0) return p + (q - p) * 6 * t;
        if (t < 1.0 / 2.0) return q;
        if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6;
        return p;
    }

    private const int CoverFirstRow = 2;
    private const int CoverMaxRow   = 200;

    private static PfmeaCoverInfo? ReadCover(XLWorkbook wb)
    {
        if (!wb.Worksheets.TryGetWorksheet("Cover", out var ws)) return null;

        var cover = new PfmeaCoverInfo();
        int blankStreak = 0;
        for (int r = CoverFirstRow; r <= CoverMaxRow; r++)
        {
            var title = (ws.Cell($"A{r}").GetValue<string?>() ?? string.Empty).Trim();
            var value = (ws.Cell($"B{r}").GetValue<string?>() ?? string.Empty).Trim();

            if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(value))
            {
                if (++blankStreak >= 3) break;
                continue;
            }

            blankStreak = 0;
            cover.Fields.Add(new CoverField
            {
                Title = title,
                Value = string.IsNullOrEmpty(value) ? null : value
            });
        }

        return cover;
    }

    private static PfmeaSheet ReadSheet(IXLWorksheet ws)
    {
        var sheet = new PfmeaSheet();
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 0;
        if (lastRow < PfmeaColumns.FirstDataRow) return sheet;

        ProcessItem? current = null;
        string? currentCode = null;

        for (int r = PfmeaColumns.FirstDataRow; r <= lastRow; r++)
        {
            var rowValues = ReadRowValues(ws, r);
            if (rowValues.All(string.IsNullOrEmpty)) continue;

            var code = CellString(ws, r, PfmeaColumns.ProcessItemCodeColumn);
            var name = CellString(ws, r, PfmeaColumns.ProcessItemNameColumn);

            if (!string.IsNullOrEmpty(code) && code != currentCode)
            {
                current = new ProcessItem
                {
                    Code = code,
                    Name = name ?? string.Empty
                };
                sheet.ProcessItems.Add(current);
                currentCode = code;
            }
            else if (current == null && string.IsNullOrEmpty(code))
            {
                continue;
            }

            var row = BuildRow(ws, r);
            current!.Rows.Add(row);

            if (current.ExternalReference == null)
            {
                var externalRef = TryExtractExternalReference(rowValues);
                if (externalRef != null) current.ExternalReference = externalRef;
            }
        }

        foreach (var item in sheet.ProcessItems)
        {
            if (item.ExternalReference != null && item.Rows.All(r => RowIsExternalReference(r, item.ExternalReference)))
            {
            }
            else if (item.Rows.Any() && !item.Rows.All(r => IsLikelyExternalReferenceRow(r)))
            {
                item.ExternalReference = null;
            }
        }

        return sheet;
    }

    private static List<string> ReadRowValues(IXLWorksheet ws, int row)
    {
        var values = new List<string>(PfmeaColumns.TotalColumns);
        for (int c = 1; c <= PfmeaColumns.TotalColumns; c++)
        {
            values.Add(CellString(ws, row, c) ?? string.Empty);
        }
        return values;
    }

    private static string? TryExtractExternalReference(IEnumerable<string> values)
    {
        foreach (var v in values)
        {
            var m = ExternalReferenceRegex.Match(v ?? string.Empty);
            if (m.Success) return m.Groups[1].Value;
        }
        return null;
    }

    private static bool IsLikelyExternalReferenceRow(PfmeaRow row)
    {
        var sampleColumns = new[]
        {
            row.ProcessStep, row.ProcessWorkElement, row.FunctionStep,
            row.FailureMode, row.FailureCause
        };
        return sampleColumns.Any(v => v != null && ExternalReferenceRegex.IsMatch(v));
    }

    private static bool RowIsExternalReference(PfmeaRow row, string reference)
    {
        var sampleColumns = new[]
        {
            row.ProcessStep, row.ProcessWorkElement, row.FailureMode,
            row.FailureCause, row.PreventionControl
        };
        return sampleColumns.All(v =>
            v == null || v.Equals($"Refer to {reference}", StringComparison.OrdinalIgnoreCase));
    }

    private static string? CellString(IXLWorksheet ws, int row, int col)
    {
        var cell = ws.Cell(row, col);
        if (cell.IsEmpty()) return null;
        var raw = cell.GetValue<string?>();
        if (raw == null) return null;
        var trimmed = raw.TrimEnd();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static PfmeaRow BuildRow(IXLWorksheet ws, int r)
    {
        var row = new PfmeaRow { SourceRowIndex = r };
        foreach (var col in PfmeaColumns.All)
            col.Set(row, CellString(ws, r, col.ExcelColumn));

        // Blank Tag defaults to "General" everywhere (matches the writer and JSON load).
        if (string.IsNullOrWhiteSpace(row.Tag)) row.Tag = "General";
        return row;
    }
}
