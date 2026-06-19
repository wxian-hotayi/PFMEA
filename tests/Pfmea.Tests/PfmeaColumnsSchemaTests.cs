using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Structural guard tests for the canonical PFMEA column mapping in PfmeaColumns.
/// These tests pin the shape of the mapping so that reader, writer, sync, and UI can
/// never silently diverge from the 35-column contract.
/// </summary>
public class PfmeaColumnsSchemaTests
{
    [Fact]
    public void All_HasExactly35Columns()
    {
        PfmeaColumns.All.Count.Should().Be(35,
            "the canonical PFMEA schema is 35 columns (A..AI)");
    }

    [Fact]
    public void All_ExcelColumnValues_AreExactly1Through35_WithNoGapsOrDuplicates()
    {
        var excelCols = PfmeaColumns.All
            .Select(c => c.ExcelColumn)
            .OrderBy(x => x)
            .ToList();

        var expected = Enumerable.Range(1, 35).ToList();
        excelCols.Should().Equal(expected,
            "ExcelColumn must cover exactly 1..35 with no gaps or duplicates");
    }

    [Fact]
    public void All_PropertyNames_AreUnique()
    {
        var names = PfmeaColumns.All.Select(c => c.Property).ToList();
        names.Should().OnlyHaveUniqueItems("every column must map to a distinct PfmeaRow property");
    }

    [Fact]
    public void All_GetSet_RoundTrip_ForEveryColumn()
    {
        // For each of the 35 columns: create a fresh PfmeaRow, call Set with a unique sentinel
        // value, then call Get and assert the same string is returned. This proves Get and Set
        // are wired to the same property and catches any cross-wired accessor pair.
        foreach (var col in PfmeaColumns.All)
        {
            var row = new PfmeaRow();
            var sentinel = $"X{col.ExcelColumn}";

            col.Set(row, sentinel);
            var got = col.Get(row);

            got.Should().Be(sentinel,
                $"column ExcelColumn={col.ExcelColumn} Property={col.Property}: " +
                $"Get should return the value previously Set");
        }
    }
}
