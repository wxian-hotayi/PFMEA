using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class JsonPfmeaRepositoryTests : IDisposable
{
    private readonly string _root;
    private readonly PathContext _ctx;
    private readonly JsonPfmeaRepository _repo;

    public JsonPfmeaRepositoryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(Path.Combine(_root, "M1"));
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new JsonPfmeaRepository(_ctx);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void CreateEmpty_WritesSkeletonJson()
    {
        var result = _repo.CreateEmpty("M1");
        result.IsSuccess.Should().BeTrue();
        _repo.Exists("M1").Should().BeTrue();
        var ml = result.Value!;
        ml.Customer.Should().Be("M1");
        ml.IsEmpty().Should().BeTrue();
        ml.Sheets.Should().ContainKeys("SMT", "BE", "Shipping");
    }

    [Fact]
    public void SaveThenLoad_RoundTripsCleanly()
    {
        var ml = PfmeaMasterList.CreateEmpty("M1", null);
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
        {
            Code = "80",
            Name = "Solder Paste Printing",
            Rows = { new PfmeaRow { SourceRowIndex = 3, FailureMode = "Smear" } }
        });

        var save = _repo.Save(ml);
        save.IsSuccess.Should().BeTrue();

        var load = _repo.Load("M1");
        load.IsSuccess.Should().BeTrue();
        var reloaded = load.Value!;
        reloaded.Sheets["SMT"].ProcessItems.Should().HaveCount(1);
        reloaded.Sheets["SMT"].ProcessItems[0].Code.Should().Be("80");
        reloaded.Sheets["SMT"].ProcessItems[0].Rows[0].FailureMode.Should().Be("Smear");
    }

    [Fact]
    public void Save_DoesNotCreateAnyBackup()
    {
        var ml = PfmeaMasterList.CreateEmpty("M1", null);
        _repo.Save(ml).IsSuccess.Should().BeTrue();
        _repo.Save(ml).IsSuccess.Should().BeTrue();

        var pfmeaDir = Path.Combine(_root, "M1", "Masterlist", "PFMEA");

        // The backup mechanism was removed, and v2 has no json/ subfolder (flat layout):
        // no backup folder, no .bak files, no json/ layer.
        Directory.Exists(Path.Combine(pfmeaDir, "backup")).Should().BeFalse();
        Directory.Exists(Path.Combine(pfmeaDir, "json")).Should().BeFalse("v2 stores the JSON flat, no json/ layer");
        Directory.EnumerateFiles(pfmeaDir, "*.bak.*").Should().BeEmpty();
    }
}
