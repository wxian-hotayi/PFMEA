using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly RevisionStore _store = new();

    public RevisionStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "RevStore_" + Guid.NewGuid().ToString("N"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void WriteSnapshot_NumbersSequentiallyFromOne()
    {
        _store.WriteSnapshot(_dir, "{\"a\":1}").Should().Be(1);
        _store.WriteSnapshot(_dir, "{\"a\":2}").Should().Be(2);
        _store.WriteSnapshot(_dir, "{\"a\":3}").Should().Be(3);

        File.Exists(Path.Combine(_dir, "rev_001.json")).Should().BeTrue();
        File.Exists(Path.Combine(_dir, "rev_003.json")).Should().BeTrue();
    }

    [Fact]
    public void WriteSnapshot_SkipsAnExistingNumber()
    {
        // Verifies NextNumber skips an existing slot. The concurrent CreateNew-collision retry path
        // requires two racing writers and is impractical to exercise deterministically in a unit test.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "rev_001.json"), "{}"); // pre-existing (e.g. another user)

        _store.WriteSnapshot(_dir, "{\"a\":2}").Should().Be(2);
    }

    [Fact]
    public void ReadSnapshot_RoundTripsContent()
    {
        var n = _store.WriteSnapshot(_dir, "{\"hello\":\"world\"}");
        _store.ReadSnapshot(_dir, n).Should().Be("{\"hello\":\"world\"}");
    }

    [Fact]
    public void List_ReadsNumberAndDateFromSnapshotMetadata()
    {
        var json = "{\"metadata\":{\"lastModifiedAt\":\"2026-01-02T03:04:05+00:00\"}}";
        _store.WriteSnapshot(_dir, json);

        var infos = _store.List(_dir);

        infos.Should().ContainSingle();
        infos[0].Number.Should().Be(1);
        infos[0].Date.Should().Be(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
    }

    [Fact]
    public void List_MissingFolder_ReturnsEmpty()
    {
        _store.List(_dir).Should().BeEmpty();
    }

    [Fact]
    public void WriteSnapshot_PrunesOldest_KeepingNewestMax()
    {
        var store = new RevisionStore { MaxRevisions = 3 };
        for (int i = 1; i <= 5; i++) store.WriteSnapshot(_dir, $"{{\"n\":{i}}}");

        store.List(_dir).Select(r => r.Number).Should().Equal(3, 4, 5);
        File.Exists(Path.Combine(_dir, "rev_001.json")).Should().BeFalse("oldest pruned FIFO");
        File.Exists(Path.Combine(_dir, "rev_005.json")).Should().BeTrue("newest kept");
    }
}
