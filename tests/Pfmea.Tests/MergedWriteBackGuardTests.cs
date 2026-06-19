using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

/// <summary>The merged write-back must refuse a non-customer value (the "MERGED" sentinel or blank), so an
/// edit made in the read-only "All customers" view can never corrupt row attribution.</summary>
public class MergedWriteBackGuardTests : IDisposable
{
    private readonly string _root;
    private readonly PathContext _ctx;
    private readonly MergedMasterlistStore _store;

    public MergedWriteBackGuardTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "MergeGuard_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _store = new MergedMasterlistStore(_ctx);
        _store.EnsureAllCells();
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private static PfmeaMasterList ListFor(string customer)
    {
        var ml = new PfmeaMasterList { Customer = customer };
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Customer = customer, Code = "10", Name = "Item",
            Rows = { new PfmeaRow { SourceRowIndex = 1, Tag = "General", Customer = customer } }
        });
        return ml;
    }

    [Fact]
    public void SaveCustomerProjection_RefusesMergedSentinel()
    {
        Action act = () => _store.SaveCustomerProjection(PPAPStoragePaths.MergedCustomerSentinel, ListFor("MERGED"));
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SaveCustomerProjection_RefusesBlankCustomer()
    {
        Action act = () => _store.SaveCustomerProjection("", ListFor(""));
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SaveCustomerProjection_AcceptsRealCustomer()
    {
        _store.SaveCustomerProjection("M1", ListFor("M1"));
        _store.LoadForCustomer("M1").Sheets["SMT"].ProcessItems.Should().ContainSingle(i => i.Code == "10");
    }

    [Fact]
    public void LoadAll_ReturnsEveryCustomersItems_TagsRetained_SentinelCustomer()
    {
        // Two customers sharing SMT Code "10" (the overlap the merge allows).
        _store.SaveCustomerProjection("M", ListFor("M"));
        _store.SaveCustomerProjection("M1", ListFor("M1"));

        var all = _store.LoadAll();

        all.Customer.Should().Be(PPAPStoragePaths.MergedCustomerSentinel);     // not a saveable value
        all.Sheets["SMT"].ProcessItems.Should().HaveCount(2);                  // both customers' "10" coexist
        all.Sheets["SMT"].ProcessItems.Select(i => i.Customer)
            .Should().BeEquivalentTo(new[] { "M", "M1" });
    }

    [Fact]
    public void Gateway_SaveForCustomer_RefusesSentinel_WhenMigrated()
    {
        // Mark the layout migrated so the gateway takes the merged branch.
        File.WriteAllText(_ctx.Ppap.StorageVersionPath, "ppap-v3");
        var gateway = new MasterlistGateway(new PpapStorageMode(_ctx), new JsonPfmeaRepository(_ctx), _store);

        var res = gateway.SaveForCustomer(ListFor(PPAPStoragePaths.MergedCustomerSentinel));

        res.IsSuccess.Should().BeFalse();
        res.ErrorCode.Should().Be(ErrorCode.ValidationFailed);
    }
}
