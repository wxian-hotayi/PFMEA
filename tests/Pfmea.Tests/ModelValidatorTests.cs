using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

/// <summary>
/// New validation contract: a model Excel is rebuildable iff every process-item Code it
/// references exists in the Masterlist. Row contents are never validated.
/// </summary>
public class ModelValidatorTests
{
    private static PfmeaRow Row(string step, string workElement, string failureMode, string? severity = null) => new()
    {
        Tag = "General",
        ProcessStep = step,
        ProcessWorkElement = workElement,
        FailureMode = failureMode,
        SeverityCurrent = severity,
    };

    private static PfmeaMasterList ListWith(string sheetKey, params ProcessItem[] items)
    {
        var ml = new PfmeaMasterList();
        ml.Sheets[sheetKey] = new PfmeaSheet { ProcessItems = items.ToList() };
        return ml;
    }

    private static ProcessItem Item(string code, string name, params PfmeaRow[] rows) =>
        new() { Code = code, Name = name, Rows = rows.ToList() };

    [Fact]
    public void Validate_Passes_WhenAllCodesExist()
    {
        var master = ListWith("SMT", Item("A1", "Solder", Row("Print", "Stencil", "No paste")));
        var model = ListWith("SMT", Item("A1", "Solder", Row("Print", "Stencil", "No paste")));

        ModelValidator.Validate(model, master).Should().BeEmpty();
    }

    [Fact]
    public void Validate_IgnoresRowDifferences_WhenCodeExists()
    {
        // Master has one row; the Excel has extra/changed/removed rows. Codes still match -> valid.
        var master = ListWith("SMT", Item("A1", "Solder", Row("Print", "Stencil", "No paste", severity: "5")));
        var model = ListWith("SMT", Item("A1", "Solder",
            Row("Print", "Stencil", "No paste", severity: "8"),
            Row("Inspect", "AOI", "Missed defect"),
            Row("Extra", "Bogus", "Made up")));

        ModelValidator.Validate(model, master).Should().BeEmpty();
    }

    [Fact]
    public void Validate_FlagsCodeNotInMasterlist()
    {
        var master = ListWith("SMT", Item("A1", "Solder", Row("Print", "Stencil", "No paste")));
        var model = ListWith("SMT", Item("Z9", "Mystery", Row("Print", "Stencil", "No paste")));

        var errors = ModelValidator.Validate(model, master);

        errors.Should().ContainSingle()
            .Which.Should().Contain("Mystery").And.Contain("does not exist in the Masterlist");
    }

    [Fact]
    public void Validate_MatchesCodeCaseInsensitively()
    {
        var master = ListWith("SMT", Item("a1", "Solder", Row("Print", "Stencil", "No paste")));
        var model = ListWith("SMT", Item("A1", "Solder"));

        ModelValidator.Validate(model, master).Should().BeEmpty();
    }

    [Fact]
    public void Validate_ReportsAcrossSheets()
    {
        var master = new PfmeaMasterList();
        master.Sheets["SMT"] = new PfmeaSheet { ProcessItems = { Item("A1", "Solder") } };
        master.Sheets["BE"] = new PfmeaSheet { ProcessItems = { Item("B1", "Cure") } };

        var model = new PfmeaMasterList();
        model.Sheets["SMT"] = new PfmeaSheet { ProcessItems = { Item("A1", "Solder") } };
        model.Sheets["BE"] = new PfmeaSheet { ProcessItems = { Item("ZZ", "Ghost") } };

        ModelValidator.Validate(model, master).Should().ContainSingle().Which.Should().Contain("Ghost");
    }
}
