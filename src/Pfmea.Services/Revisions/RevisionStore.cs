using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Revisions;

/// <summary>
/// Persists immutable, full-JSON revision snapshots as rev_NNN.json files in a folder. Numbering is
/// sequential and collision-safe (FileMode.CreateNew + retry), so concurrent writers in a shared
/// folder never clobber each other's snapshot. Knows nothing about masterlists vs models — it only
/// sees a folder and JSON strings.
/// </summary>
public sealed class RevisionStore
{
    private const string FilePrefix = "rev_";
    private const string FileExtension = ".json";
    private const int MaxAllocationAttempts = 50;

    /// <summary>Maximum revisions kept per folder. <c>0</c> (the default) means UNLIMITED — history is
    /// NEVER pruned, honoring the PPAP storage rule "never destroy history". A positive value re-enables
    /// FIFO pruning (oldest/lowest-numbered removed after each write); used only by explicit callers/tests.
    /// Numbering is never reset.</summary>
    public int MaxRevisions { get; init; } = 0;

    /// <summary>Writes <paramref name="jsonContent"/> as the next rev_NNN.json and returns its number.</summary>
    public int WriteSnapshot(string revHistFolder, string jsonContent)
    {
        Directory.CreateDirectory(revHistFolder);
        for (int attempt = 0; attempt < MaxAllocationAttempts; attempt++)
        {
            int next = NextNumber(revHistFolder);
            var path = Path.Combine(revHistFolder, $"{FilePrefix}{next:000}{FileExtension}");
            FileStream? fs = null;
            try
            {
                fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using (var writer = new StreamWriter(fs))
                {
                    fs = null; // ownership transferred to the writer; its using-dispose closes the stream
                    writer.Write(jsonContent);
                }
                PruneOldest(revHistFolder);
                return next;
            }
            catch (IOException)
            {
                // Either the number was already taken (collision → rescan/retry) OR the write failed
                // after the file was created. In both cases, if WE created an empty/partial file here,
                // remove it so the slot isn't permanently claimed, then retry with a fresh scan.
                fs?.Dispose();
                TryDeleteIfEmpty(path);
                // loop continues
            }
            catch
            {
                fs?.Dispose();
                TryDeleteIfEmpty(path);
                throw;
            }
        }
        throw new IOException(
            $"Could not allocate a revision number in '{revHistFolder}' after {MaxAllocationAttempts} attempts.");
    }

    /// <summary>Lists revisions ascending by number; date comes from each snapshot's metadata.</summary>
    public IReadOnlyList<RevisionInfo> List(string revHistFolder)
    {
        if (!Directory.Exists(revHistFolder)) return Array.Empty<RevisionInfo>();

        var list = new List<RevisionInfo>();
        foreach (var path in Directory.EnumerateFiles(revHistFolder, $"{FilePrefix}*{FileExtension}"))
        {
            var num = ParseNumber(Path.GetFileNameWithoutExtension(path));
            if (num == null) continue;
            list.Add(new RevisionInfo(num.Value, ReadDate(path), path));
        }
        return list.OrderBy(r => r.Number).ToList();
    }

    public string ReadSnapshot(string revHistFolder, int number) =>
        File.ReadAllText(Path.Combine(revHistFolder, $"{FilePrefix}{number:000}{FileExtension}"));

    /// <summary>Keeps only the newest <see cref="MaxRevisions"/> snapshots, deleting the oldest
    /// (lowest-numbered) files FIFO. Best-effort; numbering is never reset.</summary>
    private void PruneOldest(string revHistFolder)
    {
        if (MaxRevisions <= 0) return;
        var ordered = Directory.EnumerateFiles(revHistFolder, $"{FilePrefix}*{FileExtension}")
            .Select(p => (path: p, num: ParseNumber(Path.GetFileNameWithoutExtension(p))))
            .Where(x => x.num != null)
            .OrderBy(x => x.num!.Value)
            .ToList();
        for (int i = 0; i < ordered.Count - MaxRevisions; i++)
        {
            try { File.Delete(ordered[i].path); } catch { /* best effort */ }
        }
    }

    private int NextNumber(string revHistFolder)
    {
        int max = 0;
        foreach (var path in Directory.EnumerateFiles(revHistFolder, $"{FilePrefix}*{FileExtension}"))
        {
            var num = ParseNumber(Path.GetFileNameWithoutExtension(path));
            if (num != null && num.Value > max) max = num.Value;
        }
        return max + 1;
    }

    private static int? ParseNumber(string fileNameNoExt)
    {
        if (!fileNameNoExt.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(fileNameNoExt.Substring(FilePrefix.Length), out var n) ? n : (int?)null;
    }

    private static void TryDeleteIfEmpty(string path)
    {
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length == 0) File.Delete(path);
        }
        catch { /* best effort */ }
    }

    private static DateTimeOffset ReadDate(string path)
    {
        try
        {
            var ml = JsonSerializer.Deserialize<PfmeaMasterList>(File.ReadAllText(path), RevisionJson.Options);
            if (ml != null && ml.Metadata.LastModifiedAt != default) return ml.Metadata.LastModifiedAt;
        }
        catch (Exception) { /* malformed/unreadable snapshot — fall back to mtime below */ }
        return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
    }

    // ===================================================================================================
    // Phase G — wrapped 6-digit format (Rev_NNNNNN.json with the {revision,timestamp,user,action,comment,
    // data} envelope). ADDED alongside the legacy methods above, which stay byte-identical for the existing
    // RevisionStore/HistoryService test contracts. On Windows the file glob + case-insensitive ParseNumber
    // span BOTH "rev_NNN" and "Rev_NNNNNN", so NextNumber/List keep working across a mixed (transitional)
    // folder. Wrapped writes NEVER prune.
    // ===================================================================================================

    private const string WrappedNumberFormat = "000000"; // 6-digit, e.g. Rev_000001.json
    private const string WrappedFilePrefix = "Rev_";

    private static string WrappedFileName(int number) =>
        $"{WrappedFilePrefix}{number.ToString(WrappedNumberFormat)}{FileExtension}";

    /// <summary>Writes <paramref name="envelope"/> as the next Rev_NNNNNN.json and returns its number.
    /// Sequential + collision-safe (FileMode.CreateNew + retry). Never prunes — wrapped history is permanent.
    /// Stamps <see cref="RevisionEnvelope.Revision"/> with the allocated 6-digit id.</summary>
    public int WriteWrapped(string revHistFolder, RevisionEnvelope envelope)
    {
        Directory.CreateDirectory(revHistFolder);
        for (int attempt = 0; attempt < MaxAllocationAttempts; attempt++)
        {
            int next = NextNumber(revHistFolder);
            envelope.Revision = next.ToString(WrappedNumberFormat);
            var path = Path.Combine(revHistFolder, WrappedFileName(next));
            FileStream? fs = null;
            try
            {
                fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using (var writer = new StreamWriter(fs))
                {
                    fs = null; // ownership transferred to the writer
                    writer.Write(JsonSerializer.Serialize(envelope, RevisionJson.Options));
                }
                return next; // wrapped store never prunes (honors "never destroy history")
            }
            catch (IOException)
            {
                fs?.Dispose();
                TryDeleteIfEmpty(path);
            }
            catch
            {
                fs?.Dispose();
                TryDeleteIfEmpty(path);
                throw;
            }
        }
        throw new IOException(
            $"Could not allocate a revision number in '{revHistFolder}' after {MaxAllocationAttempts} attempts.");
    }

    /// <summary>Locates the file for a revision number, preferring the 6-digit wrapped name, then the
    /// legacy 3-digit name, then any file that parses to that number (mixed/odd-width folders).</summary>
    private static string? FindRevisionFile(string revHistFolder, int number)
    {
        if (!Directory.Exists(revHistFolder)) return null;
        var wrapped = Path.Combine(revHistFolder, WrappedFileName(number));
        if (File.Exists(wrapped)) return wrapped;
        var legacy = Path.Combine(revHistFolder, $"{FilePrefix}{number:000}{FileExtension}");
        if (File.Exists(legacy)) return legacy;
        foreach (var p in Directory.EnumerateFiles(revHistFolder, $"*{FileExtension}"))
            if (ParseNumber(Path.GetFileNameWithoutExtension(p)) == number) return p;
        return null;
    }

    /// <summary>True if a revision with this number exists (wrapped or legacy).</summary>
    public bool RevisionExists(string revHistFolder, int number) =>
        FindRevisionFile(revHistFolder, number) != null;

    /// <summary>DUAL-READ: returns the inner snapshot JSON for a revision — unwrapped from the envelope's
    /// <c>data</c> if the file is wrapped, or the verbatim file content if it is a legacy raw snapshot.
    /// Returns null if the revision file is missing.</summary>
    public string? ReadSnapshotData(string revHistFolder, int number)
    {
        var path = FindRevisionFile(revHistFolder, number);
        if (path == null) return null;
        var text = File.ReadAllText(path);
        return TryUnwrapData(text) ?? text;
    }

    /// <summary>Reads the full envelope for a revision. For a legacy raw snapshot, synthesizes an envelope
    /// (data = the whole file, <see cref="RevisionEnvelope.PreMerge"/> = true, date from the snapshot
    /// metadata/mtime). Returns null if the file is missing.</summary>
    public RevisionEnvelope? ReadEnvelope(string revHistFolder, int number)
    {
        var path = FindRevisionFile(revHistFolder, number);
        if (path == null) return null;
        var text = File.ReadAllText(path);
        if (IsWrapped(text))
        {
            try { return JsonSerializer.Deserialize<RevisionEnvelope>(text, RevisionJson.Options); }
            catch { /* fall through to legacy synthesis */ }
        }
        return new RevisionEnvelope
        {
            Revision = number.ToString(WrappedNumberFormat),
            Timestamp = ReadDate(path),
            User = string.Empty,
            Action = "save",
            PreMerge = true,
            Data = SafeParse(text)
        };
    }

    /// <summary>DUAL-AWARE listing: lists every revision (wrapped or legacy) ascending by number, taking
    /// the date from the envelope timestamp when wrapped, else from the snapshot metadata/mtime.</summary>
    public IReadOnlyList<RevisionInfo> ListAll(string revHistFolder)
    {
        if (!Directory.Exists(revHistFolder)) return Array.Empty<RevisionInfo>();
        var list = new List<RevisionInfo>();
        foreach (var path in Directory.EnumerateFiles(revHistFolder, $"*{FileExtension}"))
        {
            var num = ParseNumber(Path.GetFileNameWithoutExtension(path));
            if (num == null) continue;
            list.Add(new RevisionInfo(num.Value, ReadDateDual(path), path));
        }
        return list.OrderBy(r => r.Number).ToList();
    }

    private static bool IsWrapped(string fileText)
    {
        try
        {
            using var doc = JsonDocument.Parse(fileText);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("data", out _);
        }
        catch { return false; }
    }

    private static string? TryUnwrapData(string fileText)
    {
        try
        {
            using var doc = JsonDocument.Parse(fileText);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("data", out var data))
                return data.GetRawText();
        }
        catch { /* not wrapped */ }
        return null;
    }

    private static System.Text.Json.Nodes.JsonNode? SafeParse(string text)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(text); }
        catch { return null; }
    }

    private static DateTimeOffset ReadDateDual(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("data", out _)
                && doc.RootElement.TryGetProperty("timestamp", out var ts)
                && ts.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(ts.GetString(), out var dto))
                return dto;
        }
        catch { /* fall back to legacy date logic */ }
        return ReadDate(path);
    }
}
