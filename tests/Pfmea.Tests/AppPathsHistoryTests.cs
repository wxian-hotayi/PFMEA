using FluentAssertions;
using Pfmea.Services.Common;
using Xunit;

namespace Pfmea.Tests;

public class AppPathsHistoryTests
{
    private readonly AppPaths _p = new(Path.Combine(Path.GetTempPath(), "pfmea_paths_test"));

    [Fact]
    public void MasterlistRevHistFolder_IsAtDocTypeLevel_NoJsonLayer()
    {
        _p.MasterlistRevHistFolder("Cust").Should().EndWith(
            Path.Combine("Cust", "Masterlist", "PFMEA", "rev_hist"));
    }

    [Fact]
    public void PfmeaJsonPath_IsFlat_NoJsonLayer()
    {
        _p.PfmeaJsonPath("Cust").Should().EndWith(
            Path.Combine("Cust", "Masterlist", "PFMEA", "pfmea_masterlist.json"));
    }

    [Fact]
    public void MasterlistAuditLogPath_IsAtDocTypeLevel()
    {
        _p.MasterlistAuditLogPath("Cust").Should().EndWith(
            Path.Combine("Cust", "Masterlist", "PFMEA", "audit_log.json"));
    }

    [Fact]
    public void ModelRevHistFolder_IsInsidePerModelFolder()
    {
        _p.ModelRevHistFolder("Cust", "Model_A").Should().EndWith(
            Path.Combine("Cust", "Models", "PFMEA", "Model List", "Model_A", "rev_hist"));
    }

    [Fact]
    public void ModelJsonAndXlsx_LiveInPerModelFolder()
    {
        _p.ModelJsonPath("Cust", "Model_A").Should().EndWith(
            Path.Combine("Cust", "Models", "PFMEA", "Model List", "Model_A", "Model_A.json"));
        _p.ModelXlsxPath("Cust", "Model_A").Should().EndWith(
            Path.Combine("Cust", "Models", "PFMEA", "Model List", "Model_A", "Model_A.xlsx"));
    }

    [Fact]
    public void ModelsAuditLogPath_IsAtDocTypeLevel()
    {
        _p.ModelsAuditLogPath("Cust").Should().EndWith(
            Path.Combine("Cust", "Models", "PFMEA", "audit_log.json"));
    }

    [Fact]
    public void Constants_HaveExpectedValues()
    {
        AppPaths.RevHistFolderName.Should().Be("rev_hist");
        AppPaths.AuditLogFileName.Should().Be("audit_log.json");
    }
}
