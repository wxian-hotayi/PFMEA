using FluentAssertions;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// The backup mechanism was removed by request: JSON is written atomically but no <c>.bak</c> copies
/// or <c>backup/</c> folders are produced, and any leftover backup folder is cleaned up.
/// </summary>
public class JsonBackupStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public JsonBackupStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "PfmeaBackup_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "doc.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void WriteAtomic_WritesAndOverwrites_WithoutCreatingBackups()
    {
        for (int i = 0; i < 10; i++)
            JsonBackupStore.WriteAtomic(_path, $"{{\"n\":{i}}}");

        File.ReadAllText(_path).Should().Be("{\"n\":9}");                  // latest content wins
        Directory.Exists(Path.Combine(_dir, "backup")).Should().BeFalse(); // no backup folder ever created
        File.Exists(_path + ".tmp").Should().BeFalse();                    // temp file cleaned up by the move
    }

    [Fact]
    public void Delete_RemovesFile()
    {
        JsonBackupStore.WriteAtomic(_path, "{}");
        JsonBackupStore.Delete(_path);
        File.Exists(_path).Should().BeFalse();
    }

    [Fact]
    public void RemoveLegacyBackupFolder_DeletesLeftoverBackupFolder()
    {
        var backupDir = Path.Combine(_dir, "backup");
        Directory.CreateDirectory(backupDir);
        File.WriteAllText(Path.Combine(backupDir, "doc.json.bak.20240101000000000"), "{}");

        JsonBackupStore.RemoveLegacyBackupFolder(_dir);

        Directory.Exists(backupDir).Should().BeFalse();
    }
}
