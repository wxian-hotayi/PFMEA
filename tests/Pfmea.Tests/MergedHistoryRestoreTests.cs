using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class MergedHistoryRestoreTests : IDisposable
{
    private readonly string _root;

    public MergedHistoryRestoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // best-effort temp cleanup
        }
    }

    // --- helpers ---------------------------------------------------------

    private static PathContext NewCtx(string root)
    {
        var ctx = new PathContext();
        ctx.SetRoot(root);
        return ctx;
    }

    private static ProcessItem Item(string customer, string code, string name) => new()
    {
        Customer = customer,
        Code = code,
        Name = name,
        Rows =
        {
            new PfmeaRow { Customer = customer, Tag = "General", ProcessItemCode = code, ProcessStep = "step-" + code }
        }
    };

    /// <summary>Seeds the merged store with a couple of Customer-tagged SMT items and fills out the
    /// remaining cells/Cover/Metadata so Capture() is complete.</summary>
    private static MergedMasterlistStore SeededStore(PathContext ctx)
    {
        var store = new MergedMasterlistStore(ctx);
        var smt = new PfmeaSheet
        {
            ProcessItems =
            {
                Item("CustA", "A1", "Solder Paste"),
                Item("CustB", "B1", "Pick And Place")
            }
        };
        store.SaveCell(DocType.Pfmea, MasterLine.Smt, smt);
        store.EnsureAllCells();
        return store;
    }

    private static HistoryService NewHistory(PathContext ctx) =>
        new(ctx, new RevisionStore(), new AuditLog());

    // --- record / list ---------------------------------------------------

    [Fact]
    public void RecordMergedMasterlistRevision_ReturnsSequentialNumbers_AndListGrows()
    {
        var ctx = NewCtx(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        SeededStore(ctx);
        var h = NewHistory(ctx);

        h.ListMergedMasterlistRevisions().Should().BeEmpty();

        var first = h.RecordMergedMasterlistRevision("save", null);
        first.Should().Be(1);
        h.ListMergedMasterlistRevisions().Should().HaveCount(1);

        var second = h.RecordMergedMasterlistRevision("save", null);
        second.Should().Be(2);
        h.ListMergedMasterlistRevisions().Should().HaveCount(2);
        h.ListMergedMasterlistRevisions().Select(r => r.Number).Should().Equal(1, 2);
    }

    // --- load snapshot / projection -------------------------------------

    [Fact]
    public void LoadMergedSnapshot_ReturnsWholeMergedSnapshot_WithAllCustomersItemCount()
    {
        var ctx = NewCtx(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        SeededStore(ctx);
        var h = NewHistory(ctx);

        var rev = h.RecordMergedMasterlistRevision("save", null);

        var snap = h.LoadMergedSnapshot(rev);
        snap.Should().NotBeNull();
        // The whole-merged snapshot carries BOTH customers' SMT items.
        snap!.Pfmea.Should().ContainKey("SMT");
        snap.Pfmea["SMT"].ProcessItems.Should().HaveCount(2);
        snap.Pfmea["SMT"].ProcessItems.Select(i => i.Customer)
            .Should().BeEquivalentTo(new[] { "CustA", "CustB" });
    }

    [Fact]
    public void LoadMergedRevisionForView_ProjectsToRequestedCustomer()
    {
        var ctx = NewCtx(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        SeededStore(ctx);
        var h = NewHistory(ctx);

        var rev = h.RecordMergedMasterlistRevision("save", null);

        var viewA = h.LoadMergedRevisionForView(rev, "CustA");
        viewA.Should().NotBeNull();
        viewA!.Customer.Should().Be("CustA");
        viewA.Sheets["SMT"].ProcessItems.Should().ContainSingle()
            .Which.Code.Should().Be("A1");

        var viewB = h.LoadMergedRevisionForView(rev, "CustB");
        viewB.Should().NotBeNull();
        viewB!.Sheets["SMT"].ProcessItems.Should().ContainSingle()
            .Which.Code.Should().Be("B1");
    }

    // --- restore ---------------------------------------------------------

    [Fact]
    public void RestoreMergedMasterlistRevision_RevertsStore_AndAppendsNewRevision()
    {
        var ctx = NewCtx(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        var store = SeededStore(ctx);
        var h = NewHistory(ctx);

        // rev1 captures the original two-customer state.
        var rev1 = h.RecordMergedMasterlistRevision("save", null);
        rev1.Should().Be(1);
        store.LoadForCustomer("CustA").Sheets["SMT"].ProcessItems.Should().HaveCount(1);

        // Mutate: add a second item for CustA via the customer projection.
        var projA = store.LoadForCustomer("CustA");
        projA.Sheets["SMT"].ProcessItems.Add(Item("CustA", "A2", "Reflow"));
        store.SaveCustomerProjection("CustA", projA);
        store.LoadForCustomer("CustA").Sheets["SMT"].ProcessItems.Should().HaveCount(2);

        // rev2 captures the mutated state.
        var rev2 = h.RecordMergedMasterlistRevision("save", null);
        rev2.Should().Be(2);

        // Restore rev1 -> changed, store reverts, and a NEW revision is appended (append-only history).
        var result = h.RestoreMergedMasterlistRevision(rev1, "tester");
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Changed.Should().BeTrue();
        result.Value.NewRevisionNumber.Should().Be(3);

        store.LoadForCustomer("CustA").Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        store.LoadForCustomer("CustB").Sheets["SMT"].ProcessItems.Should().HaveCount(1);

        h.ListMergedMasterlistRevisions().Select(r => r.Number).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void RestoreMergedMasterlistRevision_IdenticalToCurrent_IsNoOp()
    {
        var ctx = NewCtx(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        SeededStore(ctx);
        var h = NewHistory(ctx);

        var rev = h.RecordMergedMasterlistRevision("save", null);

        // Nothing mutated since the snapshot -> restoring it changes nothing and records no new revision.
        var result = h.RestoreMergedMasterlistRevision(rev, "tester");
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Changed.Should().BeFalse();
        result.Value.NewRevisionNumber.Should().Be(0);

        h.ListMergedMasterlistRevisions().Should().HaveCount(1);
    }

    // --- pre-merge (view-only) revision ---------------------------------

    [Fact]
    public void PreMergeRevision_LoadMergedSnapshotIsNull_AndRestoreFailsValidation()
    {
        var ctx = NewCtx(Path.Combine(_root, Guid.NewGuid().ToString("N")));
        SeededStore(ctx);
        var h = NewHistory(ctx);

        // A legacy single-customer PfmeaMasterList, written as a wrapped envelope flagged PreMerge=true.
        var legacy = PfmeaMasterList.CreateEmpty("CustA", null);
        legacy.Sheets["SMT"].ProcessItems.Add(Item("CustA", "OLD1", "Legacy Item"));
        // camelCase to match how revision data is read back (RevisionJson is internal, so replicate its policy).
        var camel = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var legacyJson = JsonSerializer.Serialize(legacy, camel);

        var preMergeNum = new RevisionStore().WriteWrapped(
            ctx.Ppap.MasterRevHistFolder,
            new RevisionEnvelope
            {
                Timestamp = DateTimeOffset.UtcNow,
                User = "legacy",
                Action = "save",
                PreMerge = true,
                Data = JsonNode.Parse(legacyJson)
            });

        // It is surfaced as history...
        h.ListMergedMasterlistRevisions().Select(r => r.Number).Should().Contain(preMergeNum);

        // ...but it is NOT a restorable merged snapshot.
        h.LoadMergedSnapshot(preMergeNum).Should().BeNull();

        // The full envelope still round-trips with its PreMerge flag.
        var env = h.LoadMergedRevisionEnvelope(preMergeNum);
        env.Should().NotBeNull();
        env!.PreMerge.Should().BeTrue();

        // For-view rendering returns the single-customer legacy masterlist as-is.
        var view = h.LoadMergedRevisionForView(preMergeNum, "CustA");
        view.Should().NotBeNull();
        view!.Sheets["SMT"].ProcessItems.Should().ContainSingle()
            .Which.Code.Should().Be("OLD1");

        // Restore is gated: pre-merge revisions are view-only.
        var result = h.RestoreMergedMasterlistRevision(preMergeNum, "tester");
        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCode.ValidationFailed);
    }
}
