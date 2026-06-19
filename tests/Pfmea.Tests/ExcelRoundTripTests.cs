using System.Text.Json;
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Excel;
using Pfmea.Tests.Fixtures;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Characterization test: reading the fixture workbook, writing it back out, and reading the copy
/// must preserve every data field. This pins the reader+writer column mapping so any schema
/// misalignment (swapped Get/Set, column index shift, etc.) causes a real test failure.
/// </summary>
public class ExcelRoundTripTests : IDisposable
{
    private readonly string _dir;

    public ExcelRoundTripTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "PfmeaRoundTrip_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // All data fields except the ones the writer intentionally re-derives (code/name are stamped
    // onto every row from the owning process item) and the positional SourceRowIndex.
    private static string RowFingerprint(PfmeaRow r)
    {
        var clone = JsonSerializer.Deserialize<PfmeaRow>(JsonSerializer.Serialize(r))!;
        clone.ProcessItemCode = null;
        clone.ProcessItemName = null;
        clone.SourceRowIndex = 0;
        return JsonSerializer.Serialize(clone);
    }

    [Fact]
    public void ReadWriteRead_PreservesAllSheetsItemsAndRows()
    {
        var srcXlsx = MasterlistWorkbookFixture.Build(Path.Combine(_dir, "source.xlsx"));

        var reader = new ClosedXmlExcelReader();
        var writer = new ClosedXmlExcelWriter();

        var first = reader.Read(srcXlsx, "M1");
        first.IsSuccess.Should().BeTrue(first.ErrorMessage);
        var original = first.Value!;

        // Write the parsed data back into a fresh copy of the template, then read it again.
        var copy = Path.Combine(_dir, "roundtrip.xlsx");
        File.Copy(srcXlsx, copy);
        writer.Write(original, copy).IsSuccess.Should().BeTrue();

        var second = reader.Read(copy, "M1");
        second.IsSuccess.Should().BeTrue(second.ErrorMessage);
        var roundTripped = second.Value!;

        foreach (var key in new[] { "SMT", "BE", "Shipping" })
        {
            var a = original.Sheets[key];
            var b = roundTripped.Sheets[key];

            b.ProcessItems.Count.Should().Be(a.ProcessItems.Count, $"sheet {key} item count");

            for (int i = 0; i < a.ProcessItems.Count; i++)
            {
                var ai = a.ProcessItems[i];
                var bi = b.ProcessItems[i];
                bi.Code.Should().Be(ai.Code, $"{key}[{i}] code");
                bi.Name.Should().Be(ai.Name, $"{key}[{i}] name");
                bi.Rows.Count.Should().Be(ai.Rows.Count, $"{key} item {ai.Code} row count");

                for (int j = 0; j < ai.Rows.Count; j++)
                    RowFingerprint(bi.Rows[j]).Should().Be(
                        RowFingerprint(ai.Rows[j]), $"{key} item {ai.Code} row {j}");
            }
        }
    }

    [Fact]
    public void ReadWriteRead_PreservesCoverFields()
    {
        var srcXlsx = MasterlistWorkbookFixture.Build(Path.Combine(_dir, "source_cover.xlsx"));

        var reader = new ClosedXmlExcelReader();
        var writer = new ClosedXmlExcelWriter();

        var original = reader.Read(srcXlsx, "M1").Value!;
        var copy = Path.Combine(_dir, "roundtrip_cover.xlsx");
        File.Copy(srcXlsx, copy);
        writer.Write(original, copy).IsSuccess.Should().BeTrue();
        var roundTripped = reader.Read(copy, "M1").Value!;

        var a = original.Cover?.Fields ?? new List<CoverField>();
        var b = roundTripped.Cover?.Fields ?? new List<CoverField>();

        // The fixture writes 3 cover rows (rows 2..4), so we should round-trip exactly that many.
        a.Count.Should().BeGreaterThan(0, "fixture builds cover rows");
        b.Count.Should().Be(a.Count);
        for (int i = 0; i < a.Count; i++)
        {
            b[i].Title.Should().Be(a[i].Title, $"cover[{i}] title");
            b[i].Value.Should().Be(a[i].Value, $"cover[{i}] value");
        }
    }
}
