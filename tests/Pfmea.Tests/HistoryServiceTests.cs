using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class HistoryServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "Cust";
    private readonly PathContext _ctx;
    private readonly HistoryService _history;

    public HistoryServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "History_" + Guid.NewGuid().ToString("N"));
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _history = new HistoryService(_ctx, new RevisionStore(), new AuditLog());
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void RecordMasterlistRevision_SnapshotsLiveJsonByteForByte()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = new PfmeaMasterList { Customer = _customer };
        repo.Save(ml).IsSuccess.Should().BeTrue();
        var live = File.ReadAllText(_ctx.Paths.PfmeaJsonPath(_customer));

        var rev = _history.RecordMasterlistRevision(_customer);

        rev.Should().Be(1);
        var snapshot = File.ReadAllText(
            Path.Combine(_ctx.Paths.MasterlistRevHistFolder(_customer), "rev_001.json"));
        snapshot.Should().Be(live);
    }

    [Fact]
    public void RecordMasterlistRevision_NoLiveJson_ReturnsZero()
    {
        _history.RecordMasterlistRevision(_customer).Should().Be(0);
    }

    [Fact]
    public void RecordModelRevision_WritesUnderPerModelFolder()
    {
        var repo = new ModelRepository(_ctx);
        repo.Save(_customer, "Model_A", new PfmeaMasterList { Customer = _customer })
            .IsSuccess.Should().BeTrue();

        var rev = _history.RecordModelRevision(_customer, "Model_A");

        rev.Should().Be(1);
        File.Exists(Path.Combine(_ctx.Paths.ModelRevHistFolder(_customer, "Model_A"), "rev_001.json"))
            .Should().BeTrue();
    }

    [Fact]
    public void AppendAndReadMasterlistAudit_RoundTrips()
    {
        _history.AppendMasterlistAudit(_customer, new AuditEntry(
            DateTimeOffset.Now, "tester", "Update Cover Page", "Cover", "Cover updated",
            Array.Empty<string>(), 3));

        _history.ReadMasterlistAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Update Cover Page");
    }

    [Fact]
    public void ListMasterlistRevisions_ReturnsWrittenSnapshots()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        repo.Save(new PfmeaMasterList { Customer = _customer });
        _history.RecordMasterlistRevision(_customer);
        _history.RecordMasterlistRevision(_customer);

        _history.ListMasterlistRevisions(_customer).Select(r => r.Number)
            .Should().Equal(1, 2);
    }

    [Fact]
    public void AppendAndReadModelAudit_RoundTrips()
    {
        _history.AppendModelAudit(_customer, new AuditEntry(
            DateTimeOffset.Now, "tester", "Create Model", "Model_A", "Model created",
            Array.Empty<string>(), 1));

        _history.ReadModelAudit(_customer).Should().ContainSingle()
            .Which.Target.Should().Be("Model_A");
    }

    [Fact]
    public void LoadMasterlistRevision_ReturnsThatRevisionsData()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = new PfmeaMasterList { Customer = _customer };
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 1: empty SMT

        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "P1", Name = "Item" });
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 2: one item

        _history.LoadMasterlistRevision(_customer, 1)!.Sheets["SMT"].ProcessItems
            .Should().BeEmpty();
        _history.LoadMasterlistRevision(_customer, 2)!.Sheets["SMT"].ProcessItems
            .Should().ContainSingle().Which.Code.Should().Be("P1");
    }

    [Fact]
    public void LoadMasterlistRevision_MissingNumber_ReturnsNull()
    {
        _history.LoadMasterlistRevision(_customer, 99).Should().BeNull();
    }

    [Fact]
    public void LoadModelRevision_ReturnsThatRevisionsData()
    {
        var repo = new ModelRepository(_ctx);
        repo.Save(_customer, "Model_A", new PfmeaMasterList { Customer = _customer });
        _history.RecordModelRevision(_customer, "Model_A");

        _history.LoadModelRevision(_customer, "Model_A", 1)!.Customer.Should().Be(_customer);
        _history.LoadModelRevision(_customer, "Model_A", 5).Should().BeNull();
    }

    [Fact]
    public void RestoreMasterlistRevision_MissingRevision_ReturnsFail()
    {
        var outcome = _history.RestoreMasterlistRevision(_customer, 99, "tester");
        outcome.IsSuccess.Should().BeFalse();
        outcome.ErrorCode.Should().Be(ErrorCode.JsonNotFound);
    }

    [Fact]
    public void RestoreMasterlistRevision_OverwritesLive_AddsRevision_AndAudits()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = new PfmeaMasterList { Customer = _customer };
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 1: empty

        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "P1", Name = "Item" });
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 2: one item

        var outcome = _history.RestoreMasterlistRevision(_customer, 1, "tester");

        outcome.IsSuccess.Should().BeTrue();
        outcome.Value!.Changed.Should().BeTrue();
        outcome.Value.NewRevisionNumber.Should().Be(3);

        var liveText = File.ReadAllText(_ctx.Paths.PfmeaJsonPath(_customer));
        var rev1Text = File.ReadAllText(
            Path.Combine(_ctx.Paths.MasterlistRevHistFolder(_customer), "rev_001.json"));
        liveText.Should().Be(rev1Text); // live now byte-for-byte equals the restored snapshot

        _history.ListMasterlistRevisions(_customer).Select(r => r.Number).Should().Equal(1, 2, 3);
        _history.ReadMasterlistAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Restore Revision");
    }

    [Fact]
    public void RestoreMasterlistRevision_IdenticalToLive_DoesNothing()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        repo.Save(new PfmeaMasterList { Customer = _customer });
        _history.RecordMasterlistRevision(_customer); // rev 1 == live

        var outcome = _history.RestoreMasterlistRevision(_customer, 1, "tester");

        outcome.IsSuccess.Should().BeTrue();
        outcome.Value!.Changed.Should().BeFalse();
        _history.ListMasterlistRevisions(_customer).Should().ContainSingle(); // no new revision
        _history.ReadMasterlistAudit(_customer).Should().BeEmpty();           // no audit entry
    }
}
