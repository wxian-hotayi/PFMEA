using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class ModelRebuilderTests
{
    private static PfmeaRow Row(string tag, string failureMode) => new() { Tag = tag, FailureMode = failureMode };

    private static ProcessItem Item(string code, string name, params PfmeaRow[] rows) =>
        new() { Code = code, Name = name, Rows = rows.ToList() };

    private static PfmeaMasterList MasterWith(string sheetKey, params ProcessItem[] items)
    {
        var ml = new PfmeaMasterList { Customer = "Acme" };
        ml.Sheets[sheetKey] = new PfmeaSheet { ProcessItems = items.ToList() };
        return ml;
    }

    private static PfmeaMasterList Reference(string sheetKey, params string[] codes)
    {
        var r = new PfmeaMasterList();
        r.Sheets[sheetKey] = new PfmeaSheet
        {
            ProcessItems = codes.Select(c => new ProcessItem { Code = c, Name = "ignored" }).ToList()
        };
        return r;
    }

    [Fact]
    public void Rebuild_IncludesAllMasterlistRows()
    {
        // General/Special classification is abolished (Tag now identifies the Customer); model generation
        // includes every Masterlist row for the referenced process item, regardless of any legacy Tag value.
        var master = MasterWith("SMT", Item("A1", "Solder",
            Row("General", "G-one"),
            Row("Special", "S-one"),
            Row("", "G-blank-tag")));
        var reference = Reference("SMT", "A1");

        var model = ModelRebuilder.Rebuild(reference, master, "Acme");

        var rows = model.Sheets["SMT"].ProcessItems.Single().Rows;
        rows.Select(r => r.FailureMode).Should().BeEquivalentTo(new[] { "G-one", "S-one", "G-blank-tag" });
    }

    [Fact]
    public void Rebuild_OnlyIncludesReferencedCodes()
    {
        var master = MasterWith("SMT",
            Item("A1", "Solder", Row("General", "g1")),
            Item("A2", "Place", Row("General", "g2")));
        var reference = Reference("SMT", "A1");

        var model = ModelRebuilder.Rebuild(reference, master, "Acme");

        model.Sheets["SMT"].ProcessItems.Select(p => p.Code).Should().BeEquivalentTo(new[] { "A1" });
    }

    [Fact]
    public void Rebuild_IgnoresExcelRowContents_UsesMasterlistRows()
    {
        var master = MasterWith("SMT", Item("A1", "Solder", Row("General", "from-master")));
        var reference = new PfmeaMasterList();
        reference.Sheets["SMT"] = new PfmeaSheet
        {
            ProcessItems = { new ProcessItem { Code = "A1", Name = "Solder", Rows = { Row("General", "bogus-excel-row") } } }
        };

        var model = ModelRebuilder.Rebuild(reference, master, "Acme");

        model.Sheets["SMT"].ProcessItems.Single().Rows.Single().FailureMode.Should().Be("from-master");
    }

    [Fact]
    public void Rebuild_UsesMasterlistName_NotReferenceName()
    {
        var master = MasterWith("SMT", Item("A1", "Real Name", Row("General", "g1")));
        var reference = Reference("SMT", "A1");

        var model = ModelRebuilder.Rebuild(reference, master, "Acme");

        model.Sheets["SMT"].ProcessItems.Single().Name.Should().Be("Real Name");
    }

    [Fact]
    public void Rebuild_LoadsCoverTemplateFromMasterlist()
    {
        var master = MasterWith("SMT", Item("A1", "Solder", Row("General", "g1")));
        master.Cover = new PfmeaCoverInfo { Fields = { new CoverField { Title = "Plant", Value = "P1" } } };
        var reference = Reference("SMT", "A1");
        reference.Cover = new PfmeaCoverInfo { Fields = { new CoverField { Title = "Bogus", Value = "X" } } };

        var model = ModelRebuilder.Rebuild(reference, master, "Acme");

        model.Cover!.Fields.Should().ContainSingle().Which.Title.Should().Be("Plant");
    }

    [Fact]
    public void Rebuild_SetsCustomer()
    {
        var master = MasterWith("SMT", Item("A1", "Solder", Row("General", "g1")));
        var model = ModelRebuilder.Rebuild(Reference("SMT", "A1"), master, "Acme");
        model.Customer.Should().Be("Acme");
    }
}
