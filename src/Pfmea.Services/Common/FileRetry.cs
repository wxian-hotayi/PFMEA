namespace Pfmea.Services.Common;

/// <summary>
/// Retries a transient file operation across the brief window where another process (Excel, an
/// indexer/antivirus scan, or a just-released OS handle) still blocks the file. Uses the same backoff
/// schedule the Excel reader/writer and the model-template copy each carried separately before this was
/// unified. The final attempt is NOT guarded, so a persistent failure still surfaces the real exception.
/// </summary>
public static class FileRetry
{
    private static readonly int[] DelaysMs = { 50, 100, 200, 400, 800 };

    /// <summary>
    /// Runs <paramref name="action"/>, retrying on <see cref="IOException"/> with backoff. When
    /// <paramref name="retryUnauthorized"/> is true, also retries on <see cref="UnauthorizedAccessException"/>
    /// (matches the write path, which can hit a transient ACL/read-only race; the read and copy paths do not).
    /// </summary>
    public static void Do(Action action, bool retryUnauthorized = false)
    {
        for (int attempt = 0; attempt <= DelaysMs.Length; attempt++)
        {
            try { action(); return; }
            catch (IOException) when (attempt < DelaysMs.Length)
            {
                Thread.Sleep(DelaysMs[attempt]);
            }
            catch (UnauthorizedAccessException) when (retryUnauthorized && attempt < DelaysMs.Length)
            {
                Thread.Sleep(DelaysMs[attempt]);
            }
        }
        action(); // unreachable: the final loop iteration either returns or rethrows; kept for definiteness
    }

    /// <summary>Retrying variant of <see cref="Do"/> for an operation that returns a value (e.g. a read).</summary>
    public static T Get<T>(Func<T> func)
    {
        T result = default!;
        Do(() => result = func());
        return result;
    }
}
