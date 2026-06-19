using FluentAssertions;
using Pfmea.Services.Common;
using Xunit;

namespace Pfmea.Tests;

public class EditLockServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly string _lockPath;
    private readonly EditLockService _svc = new();

    public EditLockServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "PfmeaLock_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _lockPath = Path.Combine(_dir, "edit.lock");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void TryAcquire_Succeeds_WhenFree()
    {
        using var first = _svc.TryAcquire(_lockPath);
        first.Should().NotBeNull();
    }

    [Fact]
    public void TryAcquire_ReturnsNull_WhenAlreadyHeld()
    {
        using var first = _svc.TryAcquire(_lockPath);
        first.Should().NotBeNull();

        var second = _svc.TryAcquire(_lockPath);
        second.Should().BeNull("the lock is already held by the first holder");
    }

    [Fact]
    public void Releasing_AllowsReacquisition()
    {
        var first = _svc.TryAcquire(_lockPath);
        first.Should().NotBeNull();
        first!.Dispose();

        using var again = _svc.TryAcquire(_lockPath);
        again.Should().NotBeNull("the lock was released");
    }

    [Fact]
    public void GetHolder_ReportsCurrentUser_WhileHeld()
    {
        using var held = _svc.TryAcquire(_lockPath);
        var holder = _svc.GetHolder(_lockPath);
        holder.Should().NotBeNull();
        holder!.Should().Contain(Environment.UserName);
    }

    [Fact]
    public void GetHolder_ReturnsNull_WhenFree()
    {
        _svc.GetHolder(_lockPath).Should().BeNull();
    }
}
