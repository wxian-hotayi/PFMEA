using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Excel;

public interface IExcelWriter
{
    Result Write(PfmeaMasterList masterList, string xlsxPath);

    /// <summary>
    /// Returns true when the xlsx exists but cannot be opened for writing
    /// (typically because it is open in Excel or otherwise locked).
    /// </summary>
    bool IsLocked(string xlsxPath);
}
