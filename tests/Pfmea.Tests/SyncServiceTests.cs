using FluentAssertions;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;
using Pfmea.Tests.Fixtures;
using Xunit;

namespace Pfmea.Tests;

public class SyncServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly JsonPfmeaRepository _repo;
    private readonly SyncService _sync;
    private readonly string _xlsxPath;

    public SyncServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaSync_" + Guid.NewGuid().ToString("N"));
        var pfmeaDir = Path.Combine(_root, _customer, "Masterlist", "PFMEA");
        Directory.CreateDirectory(pfmeaDir);

        _xlsxPath = Path.Combine(pfmeaDir, "m1_pfmea_pi_masterlist.xlsx");
        MasterlistWorkbookFixture.Build(_xlsxPath);

        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new JsonPfmeaRepository(_ctx);
        _sync = new SyncService(_repo, new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void BuildReport_NoJson_ReturnsNoXlsxState()
    {
        var res = _sync.BuildReport(_customer);
        res.IsSuccess.Should().BeTrue();
        res.Value!.State.Should().Be(SyncState.NoXlsx);
    }

    [Fact]
    public void EmptyJsonVsPopulatedXlsx_ProducesDriftedState()
    {
        _repo.CreateEmpty(_customer).IsSuccess.Should().BeTrue();

        var res = _sync.BuildReport(_customer);
        res.IsSuccess.Should().BeTrue();
        res.Value!.State.Should().Be(SyncState.Empty);
        res.Value!.HasMismatches.Should().BeTrue();
    }

    [Fact]
    public void ApplyUseExcel_PopulatesJsonAndReachesInSync()
    {
        _repo.CreateEmpty(_customer).IsSuccess.Should().BeTrue();

        var initial = _sync.BuildReport(_customer).Value!;
        var decisions = initial.FileDiffs
            .Select(fd => new SyncDecision(fd.XlsxRelativePath, SyncDirection.UseExcel))
            .ToList();

        var apply = _sync.Apply(_customer, decisions);
        apply.IsSuccess.Should().BeTrue(apply.ErrorMessage);

        var after = _sync.BuildReport(_customer);
        after.IsSuccess.Should().BeTrue();
        after.Value!.State.Should().Be(SyncState.InSync);
    }
}
