# Masterlist-Driven Model Rebuild Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rebuild a model entirely from the Masterlist when a manually-created or JSON-missing model Excel is detected — the Excel is read only to discover which process items (by `Code`) the model is about; rows, order, descriptions, and cover come from the Masterlist.

**Architecture:** A rewritten `ModelValidator` validates only that each Excel process item's `Code` exists in the Masterlist. A new `ModelRebuilder` builds a fresh model from the Masterlist (General rows in, Special rows out, cover from the Masterlist template). `ModelService.ImportFromXlsx` becomes the rebuild path (validate → rebuild → save JSON + regenerate xlsx). The shared sync dialog gains an `AllowUseExcel` flag (off for models), and the MissingData prompt becomes a green "Rebuild JSON/Excel" confirm dialog.

**Tech Stack:** C# / .NET 8, WPF (CommunityToolkit.Mvvm), xUnit + FluentAssertions. Build/test via `dotnet`.

**Spec:** `docs/superpowers/specs/2026-06-04-masterlist-driven-model-rebuild-design.md`

**Conventions used in commands below:**
- Build the solution: `dotnet build PfmeaManager.sln`
- Run all tests: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
- Run one test class: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelRebuilderTests"`

---

## File Structure

| File | Responsibility | Action |
|---|---|---|
| `src/Pfmea.Services/Models/ModelValidator.cs` | Code-existence validation only | Rewrite |
| `src/Pfmea.Services/Models/ModelRebuilder.cs` | Build a fresh model from the Masterlist | Create |
| `src/Pfmea.Services/Models/ModelService.cs` | `ImportFromXlsx` rebuild flow; `ApplyModelSync` no Excel import | Modify |
| `src/Pfmea.App/ViewModels/SyncReportDialogViewModel.cs` | `AllowUseExcel` flag per file diff | Modify |
| `src/Pfmea.App/Views/Dialogs/SyncReportDialog.xaml` | Hide "Use Excel" radio when not allowed | Modify |
| `src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml(.cs)` | Themed green-button confirm dialog | Create |
| `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs` | MissingData → ConfirmDialog; model reconcile `allowUseExcel:false` | Modify |
| `tests/Pfmea.Tests/ModelValidatorTests.cs` | Tests for new validation | Rewrite |
| `tests/Pfmea.Tests/ModelRebuilderTests.cs` | Tests for the rebuilder | Create |

`ModelReconciler.cs` and `ModelReconcilerTests.cs` are **not** touched.

---

## Task 1: Rewrite `ModelValidator` to Code-existence only

**Files:**
- Modify: `src/Pfmea.Services/Models/ModelValidator.cs`
- Test: `tests/Pfmea.Tests/ModelValidatorTests.cs` (rewrite)

- [ ] **Step 1: Replace the test file with the new behavior's tests**

Overwrite `tests/Pfmea.Tests/ModelValidatorTests.cs` with:

```csharp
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
```

- [ ] **Step 2: Run the tests to verify they fail to compile / fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelValidatorTests"`
Expected: FAIL — the old `Validate` still flags row differences, so `Validate_IgnoresRowDifferences_WhenCodeExists` fails (and message assertions differ).

- [ ] **Step 3: Rewrite `ModelValidator`**

Overwrite `src/Pfmea.Services/Models/ModelValidator.cs` with:

```csharp
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Validates that a model Excel can be rebuilt from the Masterlist (the only source of truth).
/// The Excel is inspected ONLY for which process items it references (by Code); a model is
/// rebuildable iff every referenced Code exists in the corresponding Masterlist sheet. Row
/// contents, counts, order, and the cover page are never validated.
/// </summary>
public static class ModelValidator
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    /// <summary>
    /// Returns one error per process-item Code in the Excel that is missing from the Masterlist.
    /// An empty list means the model can be rebuilt.
    /// </summary>
    public static IReadOnlyList<string> Validate(PfmeaMasterList modelFromXlsx, PfmeaMasterList masterlist)
    {
        var errors = new List<string>();

        foreach (var sheetKey in SheetKeys)
        {
            var modelSheet = modelFromXlsx.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();
            var masterSheet = masterlist.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();

            var masterCodes = new HashSet<string>(
                masterSheet.ProcessItems.Select(mi => (mi.Code ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (var modelItem in modelSheet.ProcessItems)
            {
                var code = (modelItem.Code ?? string.Empty).Trim();
                if (!masterCodes.Contains(code))
                    errors.Add(
                        $"Process Item \"{Describe(modelItem.Name, code)}\" was found in the Excel but " +
                        "does not exist in the Masterlist, so the model cannot be rebuilt.");
            }
        }

        return errors;
    }

    private static string Describe(string? name, string? code)
    {
        var n = string.IsNullOrWhiteSpace(name) ? null : name!.Trim();
        var c = string.IsNullOrWhiteSpace(code) ? null : code!.Trim();
        if (n != null && c != null) return $"{c} - {n}";
        return n ?? c ?? "(unnamed)";
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelValidatorTests"`
Expected: PASS (5 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.Services/Models/ModelValidator.cs tests/Pfmea.Tests/ModelValidatorTests.cs
git commit -m "Validate models by Code existence only (ignore Excel row contents)"
```

---

## Task 2: New `ModelRebuilder`

**Files:**
- Create: `src/Pfmea.Services/Models/ModelRebuilder.cs`
- Test: `tests/Pfmea.Tests/ModelRebuilderTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/Pfmea.Tests/ModelRebuilderTests.cs`:

```csharp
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
    public void Rebuild_IncludesGeneralRows_ExcludesSpecialRows()
    {
        var master = MasterWith("SMT", Item("A1", "Solder",
            Row("General", "G-one"),
            Row("Special", "S-one"),
            Row("", "G-blank-tag")));
        var reference = Reference("SMT", "A1");

        var model = ModelRebuilder.Rebuild(reference, master, "Acme");

        var rows = model.Sheets["SMT"].ProcessItems.Single().Rows;
        rows.Select(r => r.FailureMode).Should().BeEquivalentTo(new[] { "G-one", "G-blank-tag" });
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
        // The reference (Excel) carries bogus rows that must be ignored.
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
        var reference = Reference("SMT", "A1"); // reference names are "ignored"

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

        model.Cover!.Fields.Should().ContainSingle()
            .Which.Title.Should().Be("Plant");
    }

    [Fact]
    public void Rebuild_SetsCustomer()
    {
        var master = MasterWith("SMT", Item("A1", "Solder", Row("General", "g1")));
        var model = ModelRebuilder.Rebuild(Reference("SMT", "A1"), master, "Acme");
        model.Customer.Should().Be("Acme");
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelRebuilderTests"`
Expected: FAIL — `ModelRebuilder` does not exist (compile error).

- [ ] **Step 3: Create `ModelRebuilder`**

Create `src/Pfmea.Services/Models/ModelRebuilder.cs`:

```csharp
using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Builds a fresh model from the Masterlist (the only source of truth), used when a manually-created
/// or JSON-missing model Excel is rebuilt. A full overwrite — unlike <see cref="ModelReconciler"/>,
/// which least-destructively merges Masterlist edits into an existing model.
/// <list type="bullet">
/// <item>Process items: only those the reference (Excel) targets by <c>Code</c>, taken from the
/// Masterlist in Masterlist order.</item>
/// <item>Rows: all <b>General</b> (mandatory) rows are included; <b>Special</b> (optional) rows are
/// excluded so the user enables them later.</item>
/// <item>Cover: the Masterlist's cover template (the Excel cover is ignored).</item>
/// </list>
/// </summary>
public static class ModelRebuilder
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    /// <summary>
    /// Returns a fresh model built from <paramref name="masterlist"/>, limited to the process-item
    /// Codes referenced by <paramref name="referenceModel"/> (the model read from its Excel).
    /// </summary>
    public static PfmeaMasterList Rebuild(PfmeaMasterList referenceModel, PfmeaMasterList masterlist, string customer)
    {
        var rebuilt = new PfmeaMasterList
        {
            Customer = customer,
            Cover = CloneCover(masterlist.Cover),
        };

        foreach (var sheetKey in SheetKeys)
        {
            var refSheet = referenceModel.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();
            var masterSheet = masterlist.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();

            var targetCodes = new HashSet<string>(
                refSheet.ProcessItems.Select(p => (p.Code ?? string.Empty).Trim()),
                StringComparer.OrdinalIgnoreCase);

            var outSheet = rebuilt.Sheets[sheetKey];
            foreach (var masterItem in masterSheet.ProcessItems)
            {
                var code = (masterItem.Code ?? string.Empty).Trim();
                if (!targetCodes.Contains(code)) continue;

                outSheet.ProcessItems.Add(new ProcessItem
                {
                    Code = masterItem.Code,
                    Name = masterItem.Name,
                    ExternalReference = masterItem.ExternalReference,
                    Rows = masterItem.Rows.Where(IsGeneral).Select(Clone).ToList(),
                });
            }
        }

        return rebuilt;
    }

    private static bool IsGeneral(PfmeaRow row) =>
        string.IsNullOrWhiteSpace(row.Tag) ||
        string.Equals(row.Tag.Trim(), "General", StringComparison.OrdinalIgnoreCase);

    private static PfmeaRow Clone(PfmeaRow source) =>
        JsonSerializer.Deserialize<PfmeaRow>(JsonSerializer.Serialize(source)) ?? new PfmeaRow();

    private static PfmeaCoverInfo? CloneCover(PfmeaCoverInfo? cover)
    {
        if (cover == null) return null;
        return new PfmeaCoverInfo
        {
            Fields = cover.Fields.Select(f => new CoverField { Title = f.Title, Value = f.Value }).ToList(),
        };
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelRebuilderTests"`
Expected: PASS (6 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.Services/Models/ModelRebuilder.cs tests/Pfmea.Tests/ModelRebuilderTests.cs
git commit -m "Add ModelRebuilder: build a fresh model from the Masterlist (General in, Special out)"
```

---

## Task 3: `ModelService.ImportFromXlsx` becomes the rebuild path

**Files:**
- Modify: `src/Pfmea.Services/Models/ModelService.cs`

- [ ] **Step 1: Add the Masterlist-template resolver helper**

In `src/Pfmea.Services/Models/ModelService.cs`, add this private method next to `TryLoadMasterlist` (after the `TryLoadMasterlist` method, before `CheckModelSync`):

```csharp
    /// <summary>
    /// Resolves the customer's Masterlist xlsx (the template used to regenerate model deliverables):
    /// the linked workbook recorded in the Masterlist metadata, falling back to the newest xlsx in the
    /// Masterlist folder. Returns an empty string when none can be found.
    /// </summary>
    private string ResolveMasterlistXlsx(string customer, PfmeaMasterList masterlist)
    {
        var rel = masterlist.Metadata.LinkedXlsxRelativePath;
        if (!string.IsNullOrWhiteSpace(rel))
        {
            var path = Paths.ResolveXlsx(customer, rel);
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;
        }
        return Paths.FindLinkedXlsx(customer) ?? string.Empty;
    }
```

- [ ] **Step 2: Replace the body of `ImportFromXlsx`**

Replace the entire `ImportFromXlsx` method (currently `src/Pfmea.Services/Models/ModelService.cs:137-175`) with:

```csharp
    /// <summary>
    /// Rebuilds a model from the Masterlist using a manually-created or JSON-missing Excel. The Excel
    /// is read ONLY to learn which process items (by Code) the model is about; everything else (rows,
    /// order, descriptions, cover) is rebuilt from the Masterlist. Writes the JSON and regenerates the
    /// model's xlsx from the Masterlist template, overwriting the manual file (no backup is kept).
    /// </summary>
    public Result ImportFromXlsx(string customer, string xlsxPath)
    {
        if (!File.Exists(xlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound, $"File not found: {xlsxPath}");

        var name = Path.GetFileNameWithoutExtension(xlsxPath);
        if (string.IsNullOrWhiteSpace(name))
            return Result.Fail(ErrorCode.WriteFailed, "Could not derive a model name from the file.");

        // Never clobber an existing model. The real rebuild callers (orphan auto-import, MissingData
        // rebuild) only ever target a name with no JSON on disk, so this guard never blocks a legitimate
        // rebuild — it only protects against an accidental name collision.
        if (_repo.Exists(customer, name))
            return Result.Fail(ErrorCode.WriteFailed, $"A model named '{name}' already exists.");

        // The Masterlist is the only source of truth — required to rebuild.
        var masterlist = TryLoadMasterlist(customer);
        if (masterlist == null)
            return Result.Fail(ErrorCode.ValidationFailed,
                "Cannot rebuild the model: the customer's Masterlist could not be loaded.");

        // Read the Excel ONLY to discover which process items (by Code) the model references.
        var readRes = _reader.Read(xlsxPath, customer);
        if (!readRes.IsSuccess || readRes.Value == null)
            return Result.Fail(readRes.ErrorCode, readRes.ErrorMessage ?? "Could not read the workbook.");
        var fromXlsx = readRes.Value;

        // Rebuildable only if every referenced Code exists in the Masterlist.
        var errors = ModelValidator.Validate(fromXlsx, masterlist);
        if (errors.Count > 0)
            return Result.Fail(ErrorCode.ValidationFailed, BuildValidationMessage(errors));

        // Build a fresh model entirely from the Masterlist (General rows in, Special out, cover template).
        var model = ModelRebuilder.Rebuild(fromXlsx, masterlist, customer);

        // Seed sensible dates from the file so the listed model shows real timestamps.
        try
        {
            model.Metadata.CreatedAt = File.GetCreationTimeUtc(xlsxPath);
            model.Metadata.LastModifiedAt = File.GetLastWriteTimeUtc(xlsxPath);
        }
        catch { /* keep defaults if the filesystem calls fail */ }

        // Regenerate the deliverable from the Masterlist template so JSON and Excel agree.
        var templatePath = ResolveMasterlistXlsx(customer, masterlist);
        if (string.IsNullOrWhiteSpace(templatePath) || !File.Exists(templatePath))
            return Result.Fail(ErrorCode.XlsxNotFound,
                "Cannot rebuild the model Excel: the Masterlist Excel template was not found.");

        return SaveModel(customer, name, templatePath, model);
    }
```

- [ ] **Step 3: Build to verify it compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded (0 errors). `BuildValidationMessage`, `SaveModel`, `Paths`, `_reader`, `_repo`, `TryLoadMasterlist` all already exist in the file.

- [ ] **Step 4: Fix the `ModelReconcileTests` fixture (it never set up a Masterlist)**

`ImportFromXlsx` now requires a customer Masterlist. The existing fixture creates none, so its
import tests would fail. Add a helper that uses the same sample workbook as the Masterlist (so
every Code resolves and a template exists).

In `tests/Pfmea.Tests/ModelReconcileTests.cs`, add this helper method to the class (e.g. right
after the `PlaceJunkXlsx` method, around line 57):

```csharp
    /// <summary>
    /// Establishes the customer Masterlist (rebuild source of truth) from the sample workbook, plus a
    /// Masterlist xlsx template used to regenerate model deliverables.
    /// </summary>
    private void SetUpMasterlist()
    {
        var mlFolder = _ctx.Paths.PfmeaFolder(_customer);
        Directory.CreateDirectory(mlFolder);
        var mlXlsx = Path.Combine(mlFolder, "m1_masterlist.xlsx");
        File.Copy(SampleXlsx, mlXlsx, overwrite: true);

        var ml = new ClosedXmlExcelReader().Read(mlXlsx, _customer).Value!;
        ml.Customer = _customer;
        ml.Metadata.LinkedXlsxRelativePath =
            AppPaths.Relativize(_ctx.Paths.CustomerFolder(_customer), mlXlsx);
        new JsonPfmeaRepository(_ctx).Save(ml).IsSuccess.Should().BeTrue();
    }
```

Then call `SetUpMasterlist();` at the start (right after the `if (!File.Exists(SampleXlsx)) return;`
guard) of these two tests:
- `ImportFromXlsx_CreatesJsonAndModelAppearsInList` (line 96)
- `SyncOrphans_AutoImports_ValidWorkbook` (line 136)

And update the `SyncOrphans_AutoImports_ValidWorkbook` final assertion message to reflect regeneration:

```csharp
        File.Exists(path).Should().BeTrue("the Excel deliverable is regenerated in place");
```

`ImportFromXlsx_FailsWhenModelNameAlreadyExists` (line 110) needs **no** change — the kept
"already exists" guard returns early, so it still fails as expected without a Masterlist.

- [ ] **Step 5: Run the affected integration tests**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelReconcileTests"`
Expected: PASS (all of `ModelReconcileTests`). If `ImportFromXlsx_CreatesJsonAndModelAppearsInList`
or `SyncOrphans_AutoImports_ValidWorkbook` still fail, confirm `SetUpMasterlist()` was added and
called, and that the sample workbook exists at the path in `SampleXlsx` (the tests self-skip when it
does not).

- [ ] **Step 6: Commit**

```bash
git add src/Pfmea.Services/Models/ModelService.cs tests/Pfmea.Tests/ModelReconcileTests.cs
git commit -m "ImportFromXlsx rebuilds the model from the Masterlist and regenerates the xlsx"
```

---

## Task 4: `ApplyModelSync` never imports the Excel

**Files:**
- Modify: `src/Pfmea.Services/Models/ModelService.cs`

- [ ] **Step 1: Replace the body of `ApplyModelSync`**

Replace the entire `ApplyModelSync` method (currently `src/Pfmea.Services/Models/ModelService.cs:277-315`) with:

```csharp
    /// <summary>
    /// Reconciles a model's Excel against its trusted JSON. Because the Excel is never a source of
    /// truth for a model, the only non-skip action restores the Excel from the saved JSON (discarding
    /// any manual Excel edits). <c>Skip</c> does nothing. (A full Masterlist rebuild is handled by
    /// <see cref="ImportFromXlsx"/> when no trusted JSON exists.)
    /// </summary>
    public Result ApplyModelSync(string customer, string modelName, SyncDirection direction)
    {
        if (direction == SyncDirection.Skip) return Result.Ok();

        var xlsx = Paths.ModelXlsxPath(customer, modelName);

        // UseJson (and any non-skip direction): regenerate the Excel from the saved model JSON.
        var load = _repo.Load(customer, modelName);
        if (!load.IsSuccess || load.Value == null)
            return Result.Fail(load.ErrorCode, load.ErrorMessage ?? "Model not found");
        if (!File.Exists(xlsx))
            return Result.Fail(ErrorCode.XlsxNotFound, $"The model Excel '{modelName}.xlsx' is missing.");
        return _writer.Write(load.Value, xlsx);
    }
```

- [ ] **Step 2: Build to verify it compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded. (`SyncDirection`, `_repo`, `_writer`, `Paths` already in scope.)

- [ ] **Step 3: Run the test suite**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: PASS. `ModelStorageTests.ApplyModelSync_UseJson_RegeneratesExcel_AndStaysInSync` still
passes (UseJson behavior is unchanged). Note `SyncServiceTests.ApplyUseExcel_...` exercises the
**Masterlist** `SyncService.Apply` (not `ModelService.ApplyModelSync`) and is intentionally
unaffected — do not change it. There is no `ApplyModelSync(..., UseExcel)` test to update.

- [ ] **Step 4: Commit**

```bash
git add src/Pfmea.Services/Models/ModelService.cs tests/Pfmea.Tests/
git commit -m "ApplyModelSync no longer imports the model Excel (restore Excel from JSON only)"
```

---

## Task 5: Gate the "Use Excel" radio in the shared sync dialog

**Files:**
- Modify: `src/Pfmea.App/ViewModels/SyncReportDialogViewModel.cs`
- Modify: `src/Pfmea.App/Views/Dialogs/SyncReportDialog.xaml`

This task has no unit test (WPF view-model wiring); verification is a successful build plus the manual check in Task 7.

- [ ] **Step 1: Add `AllowUseExcel` to the view models**

In `src/Pfmea.App/ViewModels/SyncReportDialogViewModel.cs`, change the `SyncReportDialogViewModel` constructor (lines 23-38) to:

```csharp
    public SyncReportDialogViewModel(SyncReport report, bool defaultUseExcel, bool allowUseExcel = true)
    {
        Customer = report.Customer;
        foreach (var fd in report.FileDiffs)
        {
            // When the Excel may not be imported (models), default to UseJson; otherwise preserve the
            // caller's default (UseExcel for an empty/first sync, else Skip).
            var initial = !allowUseExcel
                ? SyncDirection.UseJson
                : (defaultUseExcel ? SyncDirection.UseExcel : SyncDirection.Skip);
            Files.Add(new FileDiffViewModel(fd, initial, allowUseExcel));
        }

        Headline = report.TotalMismatches == 0
            ? "Everything is in sync."
            : $"{report.TotalMismatches} field {(report.TotalMismatches == 1 ? "mismatch" : "mismatches")} found across {report.FileDiffs.Count} {(report.FileDiffs.Count == 1 ? "file" : "files")}.";

        ConfirmCommand = new RelayCommand(() => { DialogResult = true; OnRequestClose?.Invoke(); });
        CancelCommand  = new RelayCommand(() => { DialogResult = false; OnRequestClose?.Invoke(); });
    }
```

Then change `FileDiffViewModel` — add the property and accept it in the constructor. Replace its constructor (lines 70-77) with:

```csharp
    public bool AllowUseExcel { get; }

    public FileDiffViewModel(FileDiff fd, SyncDirection initialDirection, bool allowUseExcel = true)
    {
        XlsxRelativePath = fd.XlsxRelativePath;
        FileName = System.IO.Path.GetFileName(fd.XlsxRelativePath);
        Count = fd.Count;
        Mismatches = new ObservableCollection<FieldDiff>(fd.Mismatches);
        SelectedDirection = initialDirection;
        AllowUseExcel = allowUseExcel;
    }
```

(The Masterlist caller in `MainViewModel.cs:928`, `new SyncReportDialogViewModel(report, defaultUseExcel)`, keeps working — `allowUseExcel` defaults to `true`.)

- [ ] **Step 2: Hide the "Use Excel" radio when not allowed**

In `src/Pfmea.App/Views/Dialogs/SyncReportDialog.xaml`, add a converter resource. Immediately after the opening `<Grid Margin="24">` (line 16), insert:

```xml
        <Grid.Resources>
            <BooleanToVisibilityConverter x:Key="BoolToVis"/>
        </Grid.Resources>
```

Then add a `Visibility` binding to the "Use Excel" radio (currently lines 138-142) so it reads:

```xml
                                    <RadioButton GroupName="{Binding XlsxRelativePath}"
                                                 IsChecked="{Binding IsUseExcel, Mode=TwoWay}"
                                                 Visibility="{Binding AllowUseExcel, Converter={StaticResource BoolToVis}}"
                                                 Content="Use Excel  →  JSON"
                                                 VerticalContentAlignment="Center"
                                                 Margin="0,0,16,0"/>
```

- [ ] **Step 3: Build to verify it compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded.

- [ ] **Step 4: Commit**

```bash
git add src/Pfmea.App/ViewModels/SyncReportDialogViewModel.cs src/Pfmea.App/Views/Dialogs/SyncReportDialog.xaml
git commit -m "Add AllowUseExcel flag to sync dialog (hide Use Excel for models)"
```

---

## Task 6: Green "Rebuild JSON/Excel" confirm dialog + wire MissingData

**Files:**
- Create: `src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml`
- Create: `src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml.cs`
- Modify: `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`

No unit test (WPF dialog); verification is a successful build plus the manual check in Task 7.

- [ ] **Step 1: Create the dialog view**

Create `src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml`:

```xml
<Window x:Class="Pfmea.App.Views.Dialogs.ConfirmDialog"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Confirm"
        SizeToContent="Height"
        Width="460"
        ResizeMode="NoResize"
        WindowStartupLocation="CenterOwner"
        Background="{DynamicResource Bg}"
        FontFamily="{StaticResource Font.Sans}"
        FontSize="13">
    <Grid Margin="24">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="24"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <TextBlock x:Name="MessageText"
                   Grid.Row="0"
                   Style="{StaticResource T.Body}"
                   Foreground="{DynamicResource Ink2}"
                   TextWrapping="Wrap"/>

        <StackPanel Grid.Row="2"
                    Orientation="Horizontal"
                    HorizontalAlignment="Right">
            <Button Style="{StaticResource Btn.Default}"
                    Content="Cancel"
                    IsCancel="True"
                    Margin="0,0,8,0"/>
            <Button x:Name="ConfirmButton"
                    Style="{StaticResource Btn.Add}"
                    Content="Confirm"
                    IsDefault="True"
                    Click="Confirm_Click"/>
        </StackPanel>
    </Grid>
</Window>
```

- [ ] **Step 2: Create the dialog code-behind**

Create `src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml.cs`:

```csharp
using System.Windows;

namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// A themed yes/no confirm dialog with a green primary action button (white text). Used for the
/// model rebuild prompt where the default MessageBox's "OK" wording was confusing.
/// </summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Shows the dialog modally; returns true when the user clicks the confirm button.</summary>
    public static bool Show(Window? owner, string title, string message, string confirmText)
    {
        var dlg = new ConfirmDialog(title, message, confirmText) { Owner = owner };
        return dlg.ShowDialog() == true;
    }
}
```

- [ ] **Step 3: Build to verify the dialog compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded.

- [ ] **Step 4: Wire the MissingData prompt to the new dialog**

In `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`, replace the `MissingData` case (currently lines 306-319) with:

```csharp
            case SyncState.MissingData:
                var doRebuild = Pfmea.App.Views.Dialogs.ConfirmDialog.Show(
                    Application.Current?.MainWindow,
                    "Model Data Missing",
                    $"The data file (JSON) for '{model.Name}' is missing — it was deleted, but the Excel is still here.\n\n" +
                    "Rebuild the model from the Masterlist? The Excel is read only to find its process items; the rows and cover are rebuilt from the Masterlist, and the Excel is regenerated to match. (Choose Cancel to leave it, or use Delete Model to remove the Excel too.)",
                    "Rebuild JSON/Excel");
                if (doRebuild)
                {
                    var res = _models.ImportFromXlsx(Customer, _pathContext.Paths.ModelXlsxPath(Customer, model.Name));
                    if (!res.IsSuccess)
                        MessageBox.Show(res.ErrorMessage ?? "Rebuild failed.", "Rebuild",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    Refresh();
                }
                return;
```

- [ ] **Step 5: Pass `allowUseExcel: false` for the model reconcile dialog**

In the same file, change the `OpenModelReconcile` construction (currently line 370):

```csharp
        var dlgVm = new SyncReportDialogViewModel(report, defaultUseExcel: false, allowUseExcel: false);
```

- [ ] **Step 6: Build to verify it compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded. (`ConfirmDialog` is referenced fully-qualified; `Application`, `MessageBox` already used in the file.)

- [ ] **Step 7: Commit**

```bash
git add src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml src/Pfmea.App/Views/Dialogs/ConfirmDialog.xaml.cs src/Pfmea.App/ViewModels/ModelsTabViewModel.cs
git commit -m "Green 'Rebuild JSON/Excel' confirm dialog for the MissingData rebuild prompt"
```

---

## Task 7: Full build, test sweep, and manual verification

**Files:** none (verification only)

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded, 0 errors.

- [ ] **Step 2: Run the entire test suite**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: All tests PASS. Confirm `ModelValidatorTests` (5) and `ModelRebuilderTests` (6) are included. Resolve any remaining failures in `ModelStorageTests`/`ModelReconcileTests` by aligning them with the new behavior (rebuild from Masterlist; Excel never imported).

- [ ] **Step 3: Manual smoke test — orphan rebuild**

Launch the app (`dotnet run --project src/Pfmea.App/Pfmea.App.csproj`). For a customer that has a Masterlist:
1. Drop a hand-made `Model_X.xlsx` into the customer's `Models/PFMEA/Model Files` folder containing valid process-item Codes but wrong/extra rows and a hand-edited cover.
2. Open the Models tab. Verify the file is auto-imported as a model whose rows come from the Masterlist (General rows present, Special rows absent) and whose cover matches the Masterlist template — not the Excel's content. Verify the `.xlsx` was regenerated.
3. Drop a `Model_Bad.xlsx` whose Code is not in the Masterlist. Verify it is reported NotImportable with the "does not exist in the Masterlist" reason.

- [ ] **Step 4: Manual smoke test — MissingData rebuild dialog**

1. Delete a model's JSON (under `Model Files/json`) while leaving its `.xlsx`.
2. Reopen the Models tab; click the model's status. Verify the confirm dialog shows a **green "Rebuild JSON/Excel"** button (white text) and a Cancel button.
3. Click "Rebuild JSON/Excel"; verify the model is rebuilt from the Masterlist and the xlsx regenerated.

- [ ] **Step 5: Manual smoke test — model drift dialog hides "Use Excel"**

1. Open a model's regenerated `.xlsx`, change a value, save, close.
2. Click the model's drift status to open the reconcile dialog. Verify only **"Use JSON → Excel"** and **"Skip"** appear (no "Use Excel"), and confirming restores the Excel from the JSON.
3. Open the Masterlist's own sync dialog and verify it still shows "Use Excel → JSON" (unchanged).

- [ ] **Step 6: Final commit (only if test files were adjusted in Step 2)**

Stage ONLY the specific test files you changed — never `git add -A` (the working tree has
unrelated PPAP changes that must not be committed). For example:

```bash
git add tests/Pfmea.Tests/ModelStorageTests.cs
git commit -m "Align model storage tests with Masterlist-driven rebuild"
```

---

## Notes for the implementer

- **Do not touch** `ModelReconciler.cs` / `ModelReconcilerTests.cs` — `PropagateProcessItem` still uses the least-destructive merge for incremental Masterlist edits to existing models.
- **No backups:** the project removed its `.bak` mechanism by request; do not reintroduce one for the overwritten Excel.
- **All-or-nothing:** if any referenced Code is missing from the Masterlist, the whole rebuild is blocked (`ModelValidator` returns errors → `ImportFromXlsx` fails before writing anything).
- **`SyncState.Invalid` / `Drifted` branches** in `ModelsTabViewModel` keep their existing logic; their messages now reflect the new validator output automatically.
