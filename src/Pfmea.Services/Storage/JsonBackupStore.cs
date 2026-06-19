namespace Pfmea.Services.Storage;

/// <summary>
/// Atomic JSON write + delete, shared by the Masterlist and Models repositories so their persistence
/// behaviour stays identical.
/// <para>
/// NOTE: the timestamped-backup mechanism (the <c>backup/</c> subfolders of <c>.bak</c> copies) was
/// removed by request. JSON is written atomically (tmp -&gt; move) but no backup copies are kept, and
/// <see cref="RemoveLegacyBackupFolder"/> deletes any leftover <c>backup/</c> folder from older builds.
/// The live JSON file remains the source of truth.
/// </para>
/// </summary>
public static class JsonBackupStore
{
    /// <summary>Name of the now-removed backup subfolder — kept only to locate and delete legacy folders.</summary>
    public const string BackupFolderName = "backup";

    /// <summary>Atomically writes JSON content (write to a temp file, then move-overwrite). No backups.</summary>
    public static void WriteAtomic(string path, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    /// <summary>Permanently deletes the JSON file (no backup is kept).</summary>
    public static void Delete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    /// <summary>
    /// Deletes a leftover <c>backup/</c> subfolder from older builds, if present. Best-effort; called
    /// during the layout migration so existing backup folders are cleaned up on next access.
    /// </summary>
    public static void RemoveLegacyBackupFolder(string parentFolder)
    {
        try
        {
            var backupDir = Path.Combine(parentFolder, BackupFolderName);
            if (Directory.Exists(backupDir)) Directory.Delete(backupDir, recursive: true);
        }
        catch
        {
            // Leave it for a later pass if it is locked / in use.
        }
    }
}
