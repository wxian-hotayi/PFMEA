using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class AuditLogTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;
    private readonly AuditLog _log = new();

    public AuditLogTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "Audit_" + Guid.NewGuid().ToString("N"));
        _path = Path.Combine(_dir, "audit_log.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static AuditEntry Entry(string action, int rev, params string[] affected) =>
        new(DateTimeOffset.Now, "tester", action, "target", "details", affected, rev);

    [Fact]
    public void Read_MissingFile_ReturnsEmpty()
    {
        _log.Read(_path).Should().BeEmpty();
    }

    [Fact]
    public void Append_CreatesFileAndAccumulatesInOrder()
    {
        _log.Append(_path, Entry("Create Process Item", 1));
        _log.Append(_path, Entry("Update Process Item", 2, "Model_A", "Model_B"));

        var entries = _log.Read(_path);
        entries.Should().HaveCount(2);
        entries[0].Action.Should().Be("Create Process Item");
        entries[1].Action.Should().Be("Update Process Item");
        entries[1].Revision.Should().Be(2);
        entries[1].AffectedModels.Should().BeEquivalentTo(new[] { "Model_A", "Model_B" });
    }

    [Fact]
    public void Append_SerializesCamelCase()
    {
        _log.Append(_path, Entry("Rebuild Model", 5));
        var raw = File.ReadAllText(_path);
        raw.Should().Contain("\"action\"").And.Contain("\"affectedModels\"").And.Contain("\"revision\"");
    }
}
