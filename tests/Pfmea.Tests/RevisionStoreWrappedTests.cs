using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionStoreWrappedTests : IDisposable
{
    private readonly string _tempRoot;

    public RevisionStoreWrappedTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch { /* best effort cleanup */ }
    }

    private string NewFolder()
    {
        var folder = Path.Combine(_tempRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static RevisionEnvelope MakeEnvelope(
        string user = "alice",
        string action = "save",
        string? comment = "note",
        DateTimeOffset? timestamp = null,
        string dataJson = "{\"k\":\"v\"}")
    {
        return new RevisionEnvelope
        {
            User = user,
            Action = action,
            Comment = comment,
            Timestamp = timestamp ?? new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            Data = JsonNode.Parse(dataJson)
        };
    }

    // Writes a legacy raw rev_NNN.json snapshot whose JSON is a camelCase PfmeaMasterList,
    // so RevisionStore.ReadDate can deserialize metadata.lastModifiedAt.
    private static string WriteLegacyRaw(string folder, int number, DateTimeOffset lastModifiedAt, string customer = "M1")
    {
        var iso = lastModifiedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz");
        var content =
            "{\n" +
            "  \"schemaVersion\": \"x\",\n" +
            $"  \"customer\": \"{customer}\",\n" +
            "  \"metadata\": {\n" +
            "    \"createdAt\": \"" + iso + "\",\n" +
            "    \"lastModifiedAt\": \"" + iso + "\"\n" +
            "  }\n" +
            "}";
        var path = Path.Combine(folder, $"rev_{number:000}.json");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void WriteWrapped_WritesRev6DigitFile()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        var num = store.WriteWrapped(folder, MakeEnvelope());

        num.Should().Be(1);
        var expected = Path.Combine(folder, "Rev_000001.json");
        File.Exists(expected).Should().BeTrue();
    }

    [Fact]
    public void WriteWrapped_NumbersSequentially()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        var a = store.WriteWrapped(folder, MakeEnvelope());
        var b = store.WriteWrapped(folder, MakeEnvelope());
        var c = store.WriteWrapped(folder, MakeEnvelope());

        a.Should().Be(1);
        b.Should().Be(2);
        c.Should().Be(3);

        File.Exists(Path.Combine(folder, "Rev_000002.json")).Should().BeTrue();
        File.Exists(Path.Combine(folder, "Rev_000003.json")).Should().BeTrue();
    }

    [Fact]
    public void WriteWrapped_StampsRevisionWith6DigitId()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        var env = MakeEnvelope();
        var num = store.WriteWrapped(folder, env);

        num.Should().Be(1);
        env.Revision.Should().Be("000001");
    }

    [Fact]
    public void ReadSnapshotData_UnwrapsWrappedEnvelopeData()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        store.WriteWrapped(folder, MakeEnvelope(dataJson: "{\"hello\":\"world\",\"n\":42}"));

        var data = store.ReadSnapshotData(folder, 1);

        data.Should().NotBeNull();
        using var doc = JsonDocument.Parse(data!);
        doc.RootElement.GetProperty("hello").GetString().Should().Be("world");
        doc.RootElement.GetProperty("n").GetInt32().Should().Be(42);
        // It must be the unwrapped inner object, NOT the envelope (no "data"/"revision" keys).
        doc.RootElement.TryGetProperty("data", out _).Should().BeFalse();
        doc.RootElement.TryGetProperty("revision", out _).Should().BeFalse();
    }

    [Fact]
    public void ReadSnapshotData_ReturnsLegacyRawFileVerbatim()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        var path = WriteLegacyRaw(folder, 1, new DateTimeOffset(2025, 5, 5, 0, 0, 0, TimeSpan.Zero));
        var raw = File.ReadAllText(path);

        var data = store.ReadSnapshotData(folder, 1);

        data.Should().Be(raw);
    }

    [Fact]
    public void ReadSnapshotData_ReturnsNullWhenMissing()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        store.ReadSnapshotData(folder, 99).Should().BeNull();
    }

    [Fact]
    public void ReadEnvelope_WrappedRoundTrips()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        var ts = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
        store.WriteWrapped(folder, MakeEnvelope(
            user: "bob",
            action: "import",
            comment: "imported set",
            timestamp: ts,
            dataJson: "{\"x\":1}"));

        var env = store.ReadEnvelope(folder, 1);

        env.Should().NotBeNull();
        env!.User.Should().Be("bob");
        env.Action.Should().Be("import");
        env.Comment.Should().Be("imported set");
        env.Timestamp.Should().Be(ts);
        env.Revision.Should().Be("000001");
        env.PreMerge.Should().BeFalse();
        env.Data.Should().NotBeNull();
        env.Data!["x"]!.GetValue<int>().Should().Be(1);
    }

    [Fact]
    public void ReadEnvelope_LegacyRawSynthesizesPreMergeTrue()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        WriteLegacyRaw(folder, 2, new DateTimeOffset(2025, 7, 8, 9, 10, 11, TimeSpan.Zero));

        var env = store.ReadEnvelope(folder, 2);

        env.Should().NotBeNull();
        env!.PreMerge.Should().BeTrue();
        env.Action.Should().Be("save");
        env.User.Should().Be(string.Empty);
        env.Revision.Should().Be("000002");
        env.Data.Should().NotBeNull();
    }

    [Fact]
    public void ReadEnvelope_MissingReturnsNull()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        store.ReadEnvelope(folder, 5).Should().BeNull();
    }

    [Fact]
    public void ListAll_SpansWrappedAndLegacyAscendingWithCorrectDates()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        // Legacy rev_001 with a known metadata.lastModifiedAt date.
        var legacyDate = new DateTimeOffset(2025, 1, 15, 0, 0, 0, TimeSpan.Zero);
        WriteLegacyRaw(folder, 1, legacyDate);

        // Wrapped Rev_000002 with a known timestamp.
        var wrappedDate = new DateTimeOffset(2026, 2, 20, 8, 30, 0, TimeSpan.Zero);
        store.WriteWrapped(folder, MakeEnvelope(timestamp: wrappedDate));

        var all = store.ListAll(folder);

        all.Should().HaveCount(2);
        all.Select(r => r.Number).Should().ContainInOrder(1, 2);

        var legacy = all.Single(r => r.Number == 1);
        var wrapped = all.Single(r => r.Number == 2);

        legacy.Date.Should().Be(legacyDate);
        wrapped.Date.Should().Be(wrappedDate);
    }

    [Fact]
    public void RevisionExists_TrueForWrappedAndLegacy_FalseOtherwise()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        store.WriteWrapped(folder, MakeEnvelope());      // Rev_000001
        WriteLegacyRaw(folder, 7, DateTimeOffset.UtcNow); // rev_007

        store.RevisionExists(folder, 1).Should().BeTrue();
        store.RevisionExists(folder, 7).Should().BeTrue();
        store.RevisionExists(folder, 99).Should().BeFalse();
    }

    [Fact]
    public void WriteWrapped_AfterLegacyRev003_AllocatesNumberFour()
    {
        var store = new RevisionStore();
        var folder = NewFolder();

        WriteLegacyRaw(folder, 3, DateTimeOffset.UtcNow);

        var num = store.WriteWrapped(folder, MakeEnvelope());

        num.Should().Be(4);
        File.Exists(Path.Combine(folder, "Rev_000004.json")).Should().BeTrue();
    }

    [Fact]
    public void DefaultStore_DoesNotPruneAfterSeveralWrites()
    {
        // Default MaxRevisions == 0 => unlimited; legacy WriteSnapshot does NOT prune.
        var store = new RevisionStore();
        store.MaxRevisions.Should().Be(0);

        var folder = NewFolder();

        for (int i = 0; i < 5; i++)
            store.WriteSnapshot(folder, "{}");

        var files = Directory.EnumerateFiles(folder, "rev_*.json").ToList();
        files.Should().HaveCount(5);
        store.List(folder).Should().HaveCount(5);
    }

    [Fact]
    public void StoreWithMaxRevisionsTwo_PrunesOldest()
    {
        var store = new RevisionStore { MaxRevisions = 2 };
        var folder = NewFolder();

        for (int i = 0; i < 5; i++)
            store.WriteSnapshot(folder, "{}");

        var remaining = store.List(folder);
        remaining.Should().HaveCount(2);
        // FIFO: oldest (lowest-numbered) removed; the two newest kept. Numbering never reset.
        remaining.Select(r => r.Number).Should().ContainInOrder(4, 5);
    }
}
