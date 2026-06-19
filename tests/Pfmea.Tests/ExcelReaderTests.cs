using FluentAssertions;
using Pfmea.Services.Excel;
using Pfmea.Tests.Fixtures;
using Xunit;

namespace Pfmea.Tests;

public class ExcelReaderTests : IDisposable
{
    private readonly string _dir;
    private readonly string _xlsxPath;

    public ExcelReaderTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "PfmeaReader_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _xlsxPath = MasterlistWorkbookFixture.Build(Path.Combine(_dir, "fixture.xlsx"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void Read_ParsesAllThreePfmeaSheets()
    {
        var reader = new ClosedXmlExcelReader();
        var result = reader.Read(_xlsxPath, "M1");

        result.IsSuccess.Should().BeTrue(result.ErrorMessage);
        var ml = result.Value!;
        ml.Customer.Should().Be("M1");
        ml.Sheets.Should().ContainKeys("SMT", "BE", "Shipping");
        // Each fixture sheet has exactly 2 process items.
        ml.Sheets["SMT"].ProcessItems.Should().HaveCount(MasterlistWorkbookFixture.ItemsPerSheet);
        ml.Sheets["BE"].ProcessItems.Should().HaveCount(MasterlistWorkbookFixture.ItemsPerSheet);
        ml.Sheets["Shipping"].ProcessItems.Should().HaveCount(MasterlistWorkbookFixture.ItemsPerSheet);
    }

    [Fact]
    public void Read_DetectsFirstProcessItemCodeAndName()
    {
        var reader = new ClosedXmlExcelReader();
        var result = reader.Read(_xlsxPath, "M1");
        result.IsSuccess.Should().BeTrue();

        var smt = result.Value!.Sheets["SMT"];
        var first = smt.ProcessItems.First(i => i.Code == MasterlistWorkbookFixture.Item1Code);
        first.Name.Should().Be(MasterlistWorkbookFixture.Item1Name);
    }

    [Fact]
    public void Read_ReturnsCorrectProcessItemCount()
    {
        var reader = new ClosedXmlExcelReader();
        var result = reader.Read(_xlsxPath, "M1");
        result.IsSuccess.Should().BeTrue();

        var smt = result.Value!.Sheets["SMT"];
        smt.ProcessItems.Count.Should().Be(MasterlistWorkbookFixture.ItemsPerSheet);
    }
}
