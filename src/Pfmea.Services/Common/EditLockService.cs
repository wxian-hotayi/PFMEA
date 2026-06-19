using System.Text;

namespace Pfmea.Services.Common;

/// <summary>A held edit lock; dispose to release it.</summary>
public interface IEditLock : IDisposable { }

/// <summary>
/// Cross-instance edit lock for shared-folder, multi-user use. Acquiring a lock holds an exclusive
/// OS handle on a small sentinel file beside the document, stamped with the current user. A second
/// instance cannot acquire the same lock, but can read the stamp to see who holds it. The OS frees
/// the handle when the lock is disposed (dialog closed) or if the app exits/crashes, so there are no
/// stale locks to clean up. Distinct from the "is the .xlsx open in Excel" check.
/// </summary>
public interface IEditLockService
{
    /// <summary>Tries to take the lock. Returns a handle on success, or null if another user holds it.</summary>
    IEditLock? TryAcquire(string lockFilePath);

    /// <summary>A human-readable description of who currently holds the lock, or null if free/unknown.</summary>
    string? GetHolder(string lockFilePath);
}

public sealed class EditLockService : IEditLockService
{
    public IEditLock? TryAcquire(string lockFilePath)
    {
        if (string.IsNullOrWhiteSpace(lockFilePath)) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lockFilePath)!);
            // Exclusive for writers (a second TryAcquire fails) but readers may see the stamp.
            var fs = new FileStream(lockFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
            var stamp = $"{Environment.UserName}|{Environment.MachineName}|{DateTimeOffset.Now:yyyy-MM-dd HH:mm}";
            var bytes = Encoding.UTF8.GetBytes(stamp);
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush();
            return new EditLock(fs, lockFilePath);
        }
        catch (IOException) { return null; }              // already held by another instance
        catch (UnauthorizedAccessException) { return null; }
    }

    public string? GetHolder(string lockFilePath)
    {
        try
        {
            if (!File.Exists(lockFilePath)) return null;
            using var fs = new FileStream(lockFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var text = reader.ReadToEnd();
            if (string.IsNullOrWhiteSpace(text)) return null;
            var parts = text.Split('|');
            return parts.Length >= 3 ? $"{parts[0]} ({parts[1]}) since {parts[2]}" : text;
        }
        catch
        {
            return null;
        }
    }

    private sealed class EditLock : IEditLock
    {
        private FileStream? _fs;
        private readonly string _path;

        public EditLock(FileStream fs, string path)
        {
            _fs = fs;
            _path = path;
        }

        public void Dispose()
        {
            try { _fs?.Dispose(); } catch { }
            _fs = null;
            // Best-effort cleanup. Fails (harmlessly) if another instance has already re-acquired it.
            try { File.Delete(_path); } catch { }
        }
    }
}
