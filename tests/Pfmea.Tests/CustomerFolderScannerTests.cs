using FluentAssertions;
using Pfmea.Services.Common;
using Pfmea.Services.Folder;
using Xunit;

namespace Pfmea.Tests;

public class CustomerFolderScannerTests : IDisposable
{
    private readonly string _root;

    public CustomerFolderScannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "PfmeaScan_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void Scan_ReturnsSortedCustomerNames()
    {
        Directory.CreateDirectory(Path.Combine(_root, "S1"));
        Directory.CreateDirectory(Path.Combine(_root, "M"));
        Directory.CreateDirectory(Path.Combine(_root, "SIX"));
        Directory.CreateDirectory(Path.Combine(_root, "M1"));

        var scanner = new CustomerFolderScanner();
        var result = scanner.Scan(_root);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().Equal("M", "M1", "S1", "SIX");
    }

    [Fact]
    public void Scan_NonexistentRoot_Fails()
    {
        var scanner = new CustomerFolderScanner();
        var result = scanner.Scan(Path.Combine(_root, "does-not-exist"));
        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCode.RootFolderNotFound);
    }

    [Fact]
    public void Scan_EmptyRoot_ReturnsEmptyList()
    {
        var scanner = new CustomerFolderScanner();
        var result = scanner.Scan(_root);
        result.IsSuccess.Should().BeTrue();
        result.Value!.Should().BeEmpty();
    }
}
