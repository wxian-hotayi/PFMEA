using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

public interface IExcelReader
{
    Result<PfmeaMasterList> Read(string xlsxPath, string customer);

    /// <summary>
    /// Reads the header fill colour of every PFMEA column for each sheet (SMT/BE/Shipping).
    /// Key = sheet category key; value = list of 34 entries (index 0 = column A) holding a
    /// hex/colour token or null when the header cell has no fill. Opened with shared read access
    /// so it succeeds even while the workbook is open in Excel.
    /// </summary>
    Result<Dictionary<string, List<string?>>> ReadHeaderColors(string xlsxPath);

    /// <summary>
    /// True when the workbook is structurally a PFMEA workbook: it opens and contains the three
    /// PFMEA worksheets (SMT/BE/Shipping). Used to decide whether an unlinked model xlsx can be
    /// imported. Opened with shared read access; returns false on any read failure.
    /// </summary>
    bool IsPfmeaWorkbook(string xlsxPath);
}
