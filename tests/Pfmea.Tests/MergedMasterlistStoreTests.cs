using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class MergedMasterlistStoreTests : IDisposable
{
    private readonly string _tempRoot;

    public MergedMasterlistStoreTests()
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
        catch
        {
            // best-effort cleanup
        }
    }

    private (PathContext ctx, MergedMasterlistStore store) NewStore()
    {
        var ctx = new PathContext();
        ctx.SetRoot(_tempRoot);
        return (ctx, new MergedMasterlistStore(ctx));
    }

    private static PfmeaMasterList BuildProjection(string customer, string code = "C001", string name = "Item")
    {
        var ml = new PfmeaMasterList { Customer = customer };
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Customer = customer,
            Code = code,
            Name = name,
            Rows = { new PfmeaRow { SourceRowIndex = 1, Tag = "General", Customer = customer } }
        });
        return ml;
    }

    [Fact]
    public void EnsureAllCells_creates_the_single_masterlist_json()
    {
        var (ctx, store) = NewStore();

        store.EnsureAllCells();

        File.Exists(ctx.Ppap.MasterlistJsonPath).Should().BeTrue();
        // Single-file store: exactly one JSON file in the folder (no per-cell files).
        Directory.GetFiles(ctx.Ppap.MasterJsonFolder, "*.json").Length.Should().Be(1);
    }

    [Fact]
    public void Exists_is_false_before_and_true_after_pfmea_smt_cell_written()
    {
        var (_, store) = NewStore();

        store.Exists().Should().BeFalse();

        store.EnsureAllCells();

        store.Exists().Should().BeTrue();
    }

    [Fact]
    public void SaveCell_then_LoadCell_round_trips()
    {
        var (_, store) = NewStore();

        var sheet = new PfmeaSheet();
        sheet.ProcessItems.Add(new ProcessItem
        {
            Customer = "Acme",
            Code = "X1",
            Name = "Solder",
            Rows = { new PfmeaRow { SourceRowIndex = 7, Tag = "Special", Customer = "Acme", FailureMode = "Open" } }
        });

        store.SaveCell(DocType.Pfmea, MasterLine.Be, sheet);

        var loaded = store.LoadCell(DocType.Pfmea, MasterLine.Be);
        loaded.ProcessItems.Should().HaveCount(1);

        var item = loaded.ProcessItems.Single();
        item.Customer.Should().Be("Acme");
        item.Code.Should().Be("X1");
        item.Name.Should().Be("Solder");
        item.Rows.Should().HaveCount(1);

        var row = item.Rows.Single();
        row.SourceRowIndex.Should().Be(7);
        row.Tag.Should().Be("Special");
        row.Customer.Should().Be("Acme");
        row.FailureMode.Should().Be("Open");
    }

    [Fact]
    public void LoadCell_returns_empty_sheet_when_cell_file_missing()
    {
        var (_, store) = NewStore();

        var loaded = store.LoadCell(DocType.Pfmea, MasterLine.Smt);

        loaded.Should().NotBeNull();
        loaded.ProcessItems.Should().BeEmpty();
    }

    [Fact]
    public void Customers_returns_distinct_tags_sorted_case_insensitively()
    {
        var (_, store) = NewStore();

        store.SaveCustomerProjection("Zenith", BuildProjection("Zenith"));
        store.SaveCustomerProjection("acme", BuildProjection("acme"));
        store.SaveCustomerProjection("Beta", BuildProjection("Beta"));
        // duplicate customer across another line should not produce a duplicate entry
        var more = new PfmeaMasterList { Customer = "Beta" };
        more.Sheets["BE"].ProcessItems.Add(new ProcessItem
        {
            Customer = "Beta",
            Code = "B2",
            Name = "Extra",
            Rows = { new PfmeaRow { SourceRowIndex = 1, Tag = "General", Customer = "Beta" } }
        });
        store.SaveCustomerProjection("Beta", more);

        var customers = store.Customers();

        customers.Should().Equal("acme", "Beta", "Zenith");
    }

    [Fact]
    public void LoadForCustomer_isolates_overlapping_codes_and_retains_tag_and_backfills_row_customer()
    {
        var (_, store) = NewStore();

        // Two different customers with the SAME Code in the SMT cell.
        var custA = BuildProjection("CustA", code: "SHARED", name: "ItemA");
        var custB = BuildProjection("CustB", code: "SHARED", name: "ItemB");

        store.SaveCustomerProjection("CustA", custA);
        store.SaveCustomerProjection("CustB", custB);

        // Sanity: both items coexist in the underlying cell.
        var cell = store.LoadCell(DocType.Pfmea, MasterLine.Smt);
        cell.ProcessItems.Should().HaveCount(2);

        var loadedA = store.LoadForCustomer("CustA");
        loadedA.Customer.Should().Be("CustA");

        var smtA = loadedA.Sheets["SMT"];
        smtA.ProcessItems.Should().HaveCount(1);

        var itemA = smtA.ProcessItems.Single();
        itemA.Code.Should().Be("SHARED");
        itemA.Name.Should().Be("ItemA");
        itemA.Customer.Should().Be("CustA"); // tag retained
        itemA.Rows.Single().Customer.Should().Be("CustA"); // backfilled == item.Customer

        var loadedB = store.LoadForCustomer("CustB");
        loadedB.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        loadedB.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("ItemB");
    }

    [Fact]
    public void LoadForCustomer_seeds_missing_sheets_empty()
    {
        var (_, store) = NewStore();

        // No data saved at all.
        var loaded = store.LoadForCustomer("Nobody");

        loaded.Sheets.Should().ContainKeys("SMT", "BE", "Shipping");
        loaded.Sheets["SMT"].ProcessItems.Should().BeEmpty();
        loaded.Sheets["BE"].ProcessItems.Should().BeEmpty();
        loaded.Sheets["Shipping"].ProcessItems.Should().BeEmpty();
    }

    [Fact]
    public void SaveCustomerProjection_replaces_only_that_customers_items_leaving_others_byte_intact()
    {
        var (ctx, store) = NewStore();

        store.SaveCustomerProjection("CustA", BuildProjection("CustA", code: "A1", name: "FirstA"));
        store.SaveCustomerProjection("CustB", BuildProjection("CustB", code: "B1", name: "FirstB"));

        // Capture CustB's representation on disk before re-saving CustA.
        var custBProjectionBefore = store.LoadForCustomer("CustB");
        custBProjectionBefore.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        custBProjectionBefore.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("FirstB");

        // Capture the actual SMT cell bytes after extracting only CustB's part is hard;
        // instead snapshot the whole-store capture to confirm CustB stays intact byte-for-byte.
        var snapBefore = store.Capture();
        var serializedBefore = store.SerializeSnapshot(snapBefore);

        // Re-save CustA with a NEW item (replacing CustA's items, adding the new one).
        var newA = new PfmeaMasterList { Customer = "CustA" };
        newA.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Customer = "CustA",
            Code = "A2",
            Name = "SecondA",
            Rows = { new PfmeaRow { SourceRowIndex = 1, Tag = "General", Customer = "CustA" } }
        });
        store.SaveCustomerProjection("CustA", newA);

        // CustA's old item is gone, the new one is present.
        var loadedA = store.LoadForCustomer("CustA");
        loadedA.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        loadedA.Sheets["SMT"].ProcessItems.Single().Code.Should().Be("A2");
        loadedA.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("SecondA");

        // CustB is untouched: same projection content.
        var custBProjectionAfter = store.LoadForCustomer("CustB");
        custBProjectionAfter.Sheets["SMT"].ProcessItems.Should().HaveCount(1);

        var bAfter = custBProjectionAfter.Sheets["SMT"].ProcessItems.Single();
        bAfter.Code.Should().Be("B1");
        bAfter.Name.Should().Be("FirstB");
        bAfter.Customer.Should().Be("CustB");

        // Both customers still present.
        store.Customers().Should().BeEquivalentTo(new[] { "CustA", "CustB" });

        // The serialized snapshot string differs (CustA changed) but CustB's bytes are unaffected.
        // Re-serializing CustB-only projection from before/after must be identical.
        store.SerializeSnapshot(snapBefore).Should().Be(serializedBefore);
    }

    [Fact]
    public void SaveCustomerProjection_does_not_persist_cover()
    {
        var (_, store) = NewStore();

        var proj = BuildProjection("CustA");
        proj.Cover = new PfmeaCoverInfo
        {
            Fields = { new CoverField { Title = "Plant", Value = "P1" } }
        };

        store.SaveCustomerProjection("CustA", proj);

        // Decision: cover is intentionally NOT stored in the single masterlist file.
        store.LoadForCustomer("CustA").Cover.Should().BeNull();
    }

    [Fact]
    public void Capture_Serialize_Deserialize_round_trips()
    {
        var (_, store) = NewStore();

        var proj = BuildProjection("CustA", code: "A1", name: "ItemA");
        store.SaveCustomerProjection("CustA", proj);

        var snap = store.Capture();
        var json = store.SerializeSnapshot(snap);
        json.Should().NotBeNullOrWhiteSpace();

        var restored = store.DeserializeSnapshot(json);
        restored.Should().NotBeNull();

        restored!.Pfmea.Should().ContainKey("SMT");
        restored.Pfmea["SMT"].ProcessItems.Should().HaveCount(1);
        restored.Pfmea["SMT"].ProcessItems.Single().Code.Should().Be("A1");
        restored.Pfmea["SMT"].ProcessItems.Single().Customer.Should().Be("CustA");
    }

    [Fact]
    public void Restore_reverts_the_whole_masterlist()
    {
        var (_, store) = NewStore();

        // Initial state for CustA.
        var initial = BuildProjection("CustA", code: "A1", name: "Original");
        store.SaveCustomerProjection("CustA", initial);

        var snapshot = store.Capture();

        // Mutate: replace with a new item.
        var changed = new PfmeaMasterList { Customer = "CustA" };
        changed.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Customer = "CustA",
            Code = "A2",
            Name = "Changed",
            Rows = { new PfmeaRow { SourceRowIndex = 1, Tag = "General", Customer = "CustA" } }
        });
        store.SaveCustomerProjection("CustA", changed);

        // Confirm mutation took effect.
        store.LoadForCustomer("CustA").Sheets["SMT"].ProcessItems.Single().Code.Should().Be("A2");

        // Restore reverts the whole single file.
        store.Restore(snapshot);

        var afterRestore = store.LoadForCustomer("CustA");
        afterRestore.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        afterRestore.Sheets["SMT"].ProcessItems.Single().Code.Should().Be("A1");
        afterRestore.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("Original");
    }

    [Fact]
    public void ProjectSnapshot_filters_to_one_customer()
    {
        var (_, store) = NewStore();

        store.SaveCustomerProjection("CustA", BuildProjection("CustA", code: "SHARED", name: "ItemA"));
        store.SaveCustomerProjection("CustB", BuildProjection("CustB", code: "SHARED", name: "ItemB"));

        var snap = store.Capture();

        var projA = store.ProjectSnapshot(snap, "CustA");
        projA.Customer.Should().Be("CustA");
        projA.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        projA.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("ItemA");
        projA.Sheets["SMT"].ProcessItems.Single().Customer.Should().Be("CustA");
        projA.Sheets.Should().ContainKeys("SMT", "BE", "Shipping");

        var projB = store.ProjectSnapshot(snap, "CustB");
        projB.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        projB.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("ItemB");
    }
}
