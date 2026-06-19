using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// Exercises <see cref="StorageMigrationV3"/> against a SYNTHETIC legacy tree built with the real
/// repositories (JsonPfmeaRepository / ModelRepository). Each [Fact] owns its own unique temp root and
/// builds its own fixture, so the facts are fully independent. Only PUBLIC APIs are used.
/// </summary>
public class StorageMigrationV3Tests : IDisposable
{
    private readonly string _temp;

    public StorageMigrationV3Tests()
    {
        _temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_temp);
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch { /* best effort */ }
    }

    // --- helpers -------------------------------------------------------------------------------------

    /// <summary>A fresh root directory under this fact's temp dir.</summary>
    private string NewRoot(string name)
    {
        var root = Path.Combine(_temp, name);
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>A backup target path OUTSIDE the root that does NOT yet exist (BackupTreeVerified aborts
    /// if the target already exists).</summary>
    private string NewBackupTarget(string name) => Path.Combine(_temp, name);

    /// <summary>Builds a masterlist for <paramref name="customer"/> with <paramref name="smtItemCount"/>
    /// SMT process items (one row each, deterministic SourceRowIndex).</summary>
    private static PfmeaMasterList MakeMasterList(string customer, int smtItemCount)
    {
        var ml = new PfmeaMasterList { Customer = customer };
        for (int i = 0; i < smtItemCount; i++)
        {
            ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem
            {
                Customer = customer,
                Code = $"{customer}-CODE-{i}",
                Name = $"{customer}-Item-{i}",
                Rows =
                {
                    new PfmeaRow { SourceRowIndex = i + 1, Tag = "General", Customer = customer, ProcessStep = "step" }
                }
            });
        }
        return ml;
    }

    /// <summary>Builds the standard two-customer legacy fixture (A with aItems SMT items, B with bItems)
    /// using the REAL JsonPfmeaRepository, plus one built model for A. Returns the configured context.</summary>
    private static PathContext BuildTwoCustomerFixture(string root, int aItems, int bItems)
    {
        var ctx = new PathContext();
        ctx.SetRoot(root);

        var repo = new JsonPfmeaRepository(ctx);
        repo.Save(MakeMasterList("A", aItems)).IsSuccess.Should().BeTrue();
        repo.Save(MakeMasterList("B", bItems)).IsSuccess.Should().BeTrue();

        // A built model for the relocation check.
        new ModelRepository(ctx).Save("A", "Model_A", new PfmeaMasterList { Customer = "A" })
            .IsSuccess.Should().BeTrue();

        return ctx;
    }

    private static int WrappedRevCount(PathContext ctx) =>
        Directory.Exists(ctx.Ppap.MasterRevHistFolder)
            ? Directory.EnumerateFiles(ctx.Ppap.MasterRevHistFolder, "Rev_*.json").Count()
            : 0;

    // --- tests ---------------------------------------------------------------------------------------

    [Fact]
    public void MigrateMasterlist_TwoCustomers_MigratesWithParityAndSortedCustomers()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 3, bItems: 2);

        var report = new StorageMigrationV3(ctx).MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup"));

        report.Migrated.Should().BeTrue(string.Join("; ", report.Errors));
        report.ParityOk.Should().BeTrue();
        report.AlreadyMigrated.Should().BeFalse();
        report.Customers.Should().Equal("A", "B"); // sorted, case-insensitive
        report.Errors.Should().BeEmpty();
    }

    [Fact]
    public void MigrateMasterlist_SmtItemsOut_EqualsSumOfSourceItems_ZeroLoss()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 4, bItems: 5);

        var report = new StorageMigrationV3(ctx).MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup"));

        report.Migrated.Should().BeTrue(string.Join("; ", report.Errors));
        report.ItemsOutPerLine["SMT"].Should().Be(4 + 5); // zero loss across A + B
    }

    [Fact]
    public void MigrateMasterlist_LoadForCustomer_ReturnsThatCustomersSourceItemCount()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 6, bItems: 3);

        new StorageMigrationV3(ctx).MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup"))
            .Migrated.Should().BeTrue();

        var projA = new MergedMasterlistStore(ctx).LoadForCustomer("A");
        projA.Sheets["SMT"].ProcessItems.Count.Should().Be(6);
        projA.Sheets.Values.Sum(s => s.ProcessItems.Count).Should().Be(6);
        projA.Sheets["SMT"].ProcessItems.Should().OnlyContain(i => i.Customer == "A");
    }

    [Fact]
    public void MigrateMasterlist_WritesStorageVersionSentinel()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 2, bItems: 2);

        new StorageMigrationV3(ctx).MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup"))
            .Migrated.Should().BeTrue();

        File.Exists(ctx.Ppap.StorageVersionPath).Should().BeTrue();
    }

    [Fact]
    public void MigrateMasterlist_SecondRun_IsAlreadyMigrated()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 2, bItems: 2);
        var migrator = new StorageMigrationV3(ctx);

        migrator.MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup1"))
            .Migrated.Should().BeTrue();

        var second = migrator.MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup2"));

        second.AlreadyMigrated.Should().BeTrue();
        second.Migrated.Should().BeFalse();
    }

    [Fact]
    public void MigrateMasterlist_DeleteSentinelThenRerun_ResumesWithoutDuplicatingRevisions()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 3, bItems: 2);
        var migrator = new StorageMigrationV3(ctx);

        migrator.MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup1"))
            .Migrated.Should().BeTrue();

        var wrappedBefore = WrappedRevCount(ctx);

        // Drop the sentinel -> a force:false rerun must RESUME (not be falsely AlreadyMigrated).
        File.Delete(ctx.Ppap.StorageVersionPath);

        var resume = migrator.MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup_resume"));

        resume.Migrated.Should().BeTrue(string.Join("; ", resume.Errors));
        resume.AlreadyMigrated.Should().BeFalse();
        resume.RevisionsMigrated.Should().Be(0); // rev-wrap guard: appends only, no duplication on resume
        WrappedRevCount(ctx).Should().Be(wrappedBefore); // wrapped Rev_ count unchanged
        File.Exists(ctx.Ppap.StorageVersionPath).Should().BeTrue(); // sentinel rewritten
    }

    [Fact]
    public void MigrateMasterlist_UnexpectedSheetKey_AbortsWithError()
    {
        // A 3rd, separate root with a customer whose pfmea_masterlist.json carries a "BADKEY" sheet.
        var badRoot = NewRoot("badroot");
        var badPfmea = Path.Combine(badRoot, "X", "Masterlist", "PFMEA");
        Directory.CreateDirectory(badPfmea);
        File.WriteAllText(
            Path.Combine(badPfmea, "pfmea_masterlist.json"),
            "{\"customer\":\"X\",\"sheets\":{\"BADKEY\":{\"processItems\":[{\"code\":\"1\",\"name\":\"n\",\"rows\":[]}]}}}");

        var badCtx = new PathContext();
        badCtx.SetRoot(badRoot);

        var badReport = new StorageMigrationV3(badCtx).MigrateMasterlist(force: false);

        badReport.Migrated.Should().BeFalse();
        badReport.Errors.Should().Contain(e => e.Contains("unexpected sheet key"));
        File.Exists(badCtx.Ppap.StorageVersionPath).Should().BeFalse(); // aborted before any write
    }

    [Fact]
    public void MigrateMasterlist_RelocatesModels_ToPpapModelJsonPath()
    {
        var root = NewRoot("ppap");
        var ctx = BuildTwoCustomerFixture(root, aItems: 2, bItems: 1);

        var report = new StorageMigrationV3(ctx).MigrateMasterlist(force: false, backupPath: NewBackupTarget("backup"));

        report.Migrated.Should().BeTrue(string.Join("; ", report.Errors));
        report.ModelsRelocated.Should().BeGreaterThanOrEqualTo(1);
        File.Exists(ctx.Ppap.ModelJsonPath("A", "Model_A")).Should().BeTrue();
    }
}
