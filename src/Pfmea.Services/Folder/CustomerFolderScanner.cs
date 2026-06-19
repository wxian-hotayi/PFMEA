using Pfmea.Services.Common;
using Pfmea.Services.Storage;

namespace Pfmea.Services.Folder;

public sealed class CustomerFolderScanner : ICustomerFolderScanner
{
    /// <summary>Top-level folders that are STRUCTURAL (Phase-G merged layout / backups), never customers.
    /// Excluded so the merged tree's <c>Master_list/</c> and <c>Models/</c> are not listed as fake customers
    /// (and a per-customer op like CreateEmpty can never scatter files into them).</summary>
    private static readonly HashSet<string> StructuralFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        PPAPStoragePaths.MasterListFolderName, // "Master_list"
        PPAPStoragePaths.ModelsFolderName,     // "Models"
        JsonBackupStore.BackupFolderName,      // "backup"
    };

    public Result<IReadOnlyList<string>> Scan(string rootFolder)
    {
        if (string.IsNullOrWhiteSpace(rootFolder))
            return Result<IReadOnlyList<string>>.Fail(ErrorCode.RootFolderNotFound, "Root folder path is empty.");

        if (!Directory.Exists(rootFolder))
            return Result<IReadOnlyList<string>>.Fail(ErrorCode.RootFolderNotFound, $"Root folder not found: {rootFolder}");

        var customers = Directory.EnumerateDirectories(rootFolder, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrEmpty(name))
            .Select(name => name!)
            .Where(name => !StructuralFolders.Contains(name)
                && !name.StartsWith(".", StringComparison.Ordinal)
                && !name.StartsWith("PPAP_backup", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Result<IReadOnlyList<string>>.Ok(customers);
    }
}
