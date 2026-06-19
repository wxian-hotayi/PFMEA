using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Models;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class CustomerTagSchemaTests : IDisposable
{
    private readonly string _tempRoot;

    public CustomerTagSchemaTests()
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

    private JsonPfmeaRepository CreateRepository()
    {
        var ctx = new PathContext();
        ctx.SetRoot(_tempRoot);
        return new JsonPfmeaRepository(ctx);
    }

    [Fact]
    public void Load_BackfillsItemAndRowCustomerAndTag_ViaEnsureCanonicalShape()
    {
        var repo = CreateRepository();

        // A master list whose per-item/per-row customer + tag are NOT populated.
        var master = new PfmeaMasterList { Customer = "M1" };
        var item = new ProcessItem
        {
            // item.Customer left as default (empty string) so backfill applies.
            Code = "P-100",
            Name = "Placement"
        };
        item.Rows.Add(new PfmeaRow
        {
            SourceRowIndex = 0,
            Customer = null,
            Tag = null,
            ProcessStep = "Step A"
        });
        item.Rows.Add(new PfmeaRow
        {
            SourceRowIndex = 1,
            Customer = null,
            Tag = null,
            ProcessStep = "Step B"
        });
        master.GetSheet(SheetCategory.Smt).ProcessItems.Add(item);

        var saveResult = repo.Save(master);
        saveResult.IsSuccess.Should().BeTrue();

        var loadResult = repo.Load("M1");
        loadResult.IsSuccess.Should().BeTrue();
        loadResult.Value.Should().NotBeNull();

        var loaded = loadResult.Value!;
        loaded.Customer.Should().Be("M1");

        var loadedItems = loaded.Sheets.Values.SelectMany(s => s.ProcessItems).ToList();
        loadedItems.Should().NotBeEmpty();

        foreach (var loadedItem in loadedItems)
        {
            loadedItem.Customer.Should().Be("M1");
            loadedItem.Rows.Should().NotBeEmpty();
            foreach (var row in loadedItem.Rows)
            {
                row.Customer.Should().Be("M1");
                row.Tag.Should().Be("General");
            }
        }
    }

    [Fact]
    public void RowsEqual_IgnoresCustomerDifference()
    {
        var a = new PfmeaRow
        {
            SourceRowIndex = 5,
            Customer = "M1",
            Tag = "General",
            ProcessStep = "Solder Paste",
            FailureMode = "Insufficient paste"
        };
        var b = new PfmeaRow
        {
            SourceRowIndex = 5,
            Customer = "M2",
            Tag = "General",
            ProcessStep = "Solder Paste",
            FailureMode = "Insufficient paste"
        };

        PfmeaRowComparison.RowsEqual(a, b).Should().BeTrue();

        var changed = PfmeaRowComparison.ChangedColumns(a, b);
        changed.Should().NotContain("Customer");
        changed.Should().BeEmpty();
    }

    [Fact]
    public void RowsEqual_DetectsRealContentDifference()
    {
        var a = new PfmeaRow
        {
            SourceRowIndex = 5,
            Customer = "M1",
            Tag = "General",
            ProcessStep = "Solder Paste"
        };
        var b = new PfmeaRow
        {
            SourceRowIndex = 5,
            Customer = "M1",
            Tag = "General",
            ProcessStep = "Reflow"
        };

        PfmeaRowComparison.RowsEqual(a, b).Should().BeFalse();

        var changed = PfmeaRowComparison.ChangedColumns(a, b);
        changed.Should().Contain(nameof(PfmeaRow.ProcessStep));
        changed.Should().NotContain("Customer");
    }
}
