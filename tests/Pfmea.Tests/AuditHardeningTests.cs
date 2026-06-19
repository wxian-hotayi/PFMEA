using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class AuditHardeningTests : IDisposable
{
    private readonly string _tempRoot;

    public AuditHardeningTests()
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

    private string NewAuditPath()
        => Path.Combine(_tempRoot, Guid.NewGuid().ToString("N"), "audit_log.json");

    private static AuditEntry MakeEntry(
        string action = "Create",
        string target = "Model-A",
        int revision = 1,
        string customer = "")
        => new AuditEntry(
            Timestamp: DateTimeOffset.UtcNow,
            User: "tester",
            Action: action,
            Target: target,
            Details: "details",
            AffectedModels: new List<string> { "M1", "M2" },
            Revision: revision,
            Customer: customer);

    [Fact]
    public void Append_Twice_KeepsBothEntries()
    {
        var log = new AuditLog();
        var path = NewAuditPath();

        var first = MakeEntry(action: "Create", revision: 1);
        var second = MakeEntry(action: "Update", revision: 2);

        log.Append(path, first);
        log.Append(path, second);

        var entries = log.Read(path);

        entries.Should().HaveCount(2);
        entries[0].Action.Should().Be("Create");
        entries[0].Revision.Should().Be(1);
        entries[1].Action.Should().Be("Update");
        entries[1].Revision.Should().Be(2);
    }

    [Fact]
    public void Customer_RoundTrips_ThroughAppendAndRead()
    {
        var log = new AuditLog();
        var path = NewAuditPath();

        var entry = MakeEntry(customer: "Acme Corp");
        log.Append(path, entry);

        var entries = log.Read(path);

        entries.Should().ContainSingle();
        entries[0].Customer.Should().Be("Acme Corp");
    }

    [Fact]
    public void SevenArgConstructor_StillWorks_CustomerDefaultsToEmpty()
    {
        var entry = new AuditEntry(
            DateTimeOffset.UtcNow,
            "user",
            "Action",
            "Target",
            "Details",
            new List<string> { "M1" },
            5);

        entry.Customer.Should().Be(string.Empty);

        var log = new AuditLog();
        var path = NewAuditPath();
        log.Append(path, entry);

        var entries = log.Read(path);
        entries.Should().ContainSingle();
        entries[0].Customer.Should().Be(string.Empty);
    }

    [Fact]
    public void ReadStrict_MissingFile_ReturnsEmpty()
    {
        var log = new AuditLog();
        var path = NewAuditPath();

        File.Exists(path).Should().BeFalse();

        var entries = log.ReadStrict(path);

        entries.Should().BeEmpty();
    }

    [Fact]
    public void ReadStrict_ExistingCorruptFile_Throws()
    {
        var log = new AuditLog();
        var path = NewAuditPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ this is not valid json ][");

        Action act = () => log.ReadStrict(path);

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Append_OnCorruptExistingFile_Throws_AndDoesNotOverwrite()
    {
        var log = new AuditLog();
        var path = NewAuditPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        const string corrupt = "{ corrupt audit content not an array ]";
        File.WriteAllText(path, corrupt);

        var entry = MakeEntry();

        Action act = () => log.Append(path, entry);

        act.Should().Throw<Exception>();

        // The corrupt file must remain untouched: the guard aborts the write
        // rather than wiping history with a single entry.
        File.ReadAllText(path).Should().Be(corrupt);
    }

    [Fact]
    public void LenientRead_OnCorruptFile_ReturnsEmpty()
    {
        var log = new AuditLog();
        var path = NewAuditPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<<<not json at all>>>");

        var entries = log.Read(path);

        entries.Should().BeEmpty();
    }

    [Fact]
    public void WriteAll_ReplacesEntireLog_AndPreservesPerEntryCustomer()
    {
        var log = new AuditLog();
        var path = NewAuditPath();

        // Seed the log with two appended entries first.
        log.Append(path, MakeEntry(action: "Seed1", revision: 1, customer: "OldCust"));
        log.Append(path, MakeEntry(action: "Seed2", revision: 2, customer: "OldCust"));
        log.Read(path).Should().HaveCount(2);

        // WriteAll replaces the whole log in one pass.
        var replacement = new List<AuditEntry>
        {
            MakeEntry(action: "New1", revision: 10, customer: "CustA"),
            MakeEntry(action: "New2", revision: 20, customer: "CustB"),
            MakeEntry(action: "New3", revision: 30, customer: ""),
        };

        log.WriteAll(path, replacement);

        var entries = log.Read(path);

        entries.Should().HaveCount(3);
        entries.Select(e => e.Action).Should().ContainInOrder("New1", "New2", "New3");
        entries[0].Customer.Should().Be("CustA");
        entries[1].Customer.Should().Be("CustB");
        entries[2].Customer.Should().Be(string.Empty);

        // None of the old entries survive the full replacement.
        entries.Should().NotContain(e => e.Action == "Seed1" || e.Action == "Seed2");
    }
}
