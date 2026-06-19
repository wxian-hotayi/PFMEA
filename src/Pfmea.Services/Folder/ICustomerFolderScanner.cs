using Pfmea.Services.Common;

namespace Pfmea.Services.Folder;

public interface ICustomerFolderScanner
{
    Result<IReadOnlyList<string>> Scan(string rootFolder);
}
