# Model Restore (content-protected) + Masterlist-Restore Propagation — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Enable model Restore that only reverts model-local changes (Special-row add/delete + ordering) while surfacing and protecting Masterlist-owned content drift, and make a Masterlist restore propagate the reverted content to impacted models.

**Architecture:** All decision logic is pure and unit-tested in `Pfmea.Services.Models` — a row comparison helper, a Masterlist-revision diff, and a model-restore planner that reuses the tested `ModelReconciler`. The WPF layer (`Pfmea.Tests` can't reference it) only renders a conflict dialog and wires the existing propagation methods (`PropagateProcessItem`, `RemoveProcessItemFromModels`) and the model-impact dialog.

**Tech Stack:** C#/.NET 8, WPF, CommunityToolkit.Mvvm, xUnit + FluentAssertions.

**Spec:** `docs/superpowers/specs/2026-06-08-model-restore-and-masterlist-propagation-design.md`

**Branch:** `feature/masterlist-driven-model-rebuild` (already checked out).

**Build/test note:** Close the running WPF app before building, or `dotnet build` fails with MSB3021/MSB3027 copy-lock errors (not compile errors). Commands assume repo root as the working directory.

---

## Background the implementer needs

- A model and the Masterlist are both `PfmeaMasterList` with `Sheets["SMT"|"BE"|"Shipping"]`, each a `PfmeaSheet` with `List<ProcessItem> ProcessItems`. A `ProcessItem` has `Code`, `Name`, `ExternalReference`, `List<PfmeaRow> Rows`. A `PfmeaRow` has `int SourceRowIndex`, `string? Tag`, and ~33 `string?` content columns.
- `ModelReconciler.Reconcile(ProcessItem modelItem, ProcessItem masterItem)` → `List<PfmeaRow>`: walks the model item's rows in order, replaces each with the Masterlist row of the same `SourceRowIndex` (FIFO per index), drops rows the Masterlist deleted, appends new **General** (Tag null/"General") rows. (Public static, `Pfmea.Services.Models`.)
- `IModelService` (impl `ModelService`, `Pfmea.Services.Models`):
  - `Result SaveModel(string customer, string modelName, string masterlistXlsxPath, PfmeaMasterList model, AuditContext? audit = null)` — writes JSON + regenerates the Excel + records a model revision (+ audit when `audit != null`).
  - `Result<PfmeaMasterList> LoadModel(string customer, string modelName)`.
  - `IReadOnlyList<string> FindModelsUsingProcessItem(string customer, string sheetKey, string processItemCode)`.
  - `ModelSyncSummary PropagateProcessItem(string customer, string sheetKey, ProcessItem masterItem, string masterlistXlsxPath)` — reconciles every model using the item to the given Masterlist version.
  - `ModelSyncSummary RemoveProcessItemFromModels(string customer, string sheetKey, string processItemCode, string masterlistXlsxPath)`.
  - `bool IsModelXlsxLocked(string customer, string modelName)`.
  - `ModelSyncSummary` has `int Updated` and `IReadOnlyList<string> Failures`.
- `IHistoryService.LoadModelRevision(customer, model, n)` / `LoadMasterlistRevision(customer, n)` → `PfmeaMasterList?`.
- `AuditContext` ctor: `(string Action, string Target, string Details, IReadOnlyList<string>? AffectedModels = null)`. (`Pfmea.Services.Revisions`.)
- `MainViewModel` (Pfmea.App) already has: `_history`, `_repo`, `_writer`, `_modelService`, `_currentMasterList`, `SelectedCustomer`, `ResolveMasterlistXlsx()`, `IsXlsxLockedWarn()`, `BindMasterList()`, `RunSyncCheck()`, `ConfirmModelImpact(IReadOnlyList<string>, string)`, `StatusMessage`, and the current `RestoreMasterlistRevision(string customer, int number)` (Part B will replace it). It `using`s `Pfmea.Services.Models`, `Pfmea.Services.Revisions`, `System.Collections.Generic`, `System.Linq` (via existing code), `System.Windows`.
- `ModelsTabViewModel` (Pfmea.App) already has: `_models` (IModelService), `_history`, `Customer`, `SelectedModel`, `LoadMasterlist()`, `MasterlistXlsxPath(PfmeaMasterList)`, `Refresh()`, and `History()` which builds a `RevisionHistoryContext` with `Restore = null`. It `using`s `Pfmea.Services.Models`, `Pfmea.Services.Revisions`, `System`, `System.Windows`.
- The `RevisionHistoryContext` (Pfmea.App.ViewModels) has `Func<int,bool>? Restore`; `CanRestore => Restore != null`. Supplying a non-null `Restore` automatically enables the model window's Restore segment.

---

## File Structure

Create (Services, pure + tested):
- `src/Pfmea.Services/Models/PfmeaRowComparison.cs` — row content equality + changed-column list.
- `src/Pfmea.Services/Models/MasterlistRevisionDiff.cs` — `Compute` + `MasterlistDiff`/`MasterlistChangedItem`/`MasterlistItemRef`.
- `src/Pfmea.Services/Models/ModelRestorePlan.cs` — `ModelRestorePlan`/`RestoreConflict`/`RestoreRowDiff` records.
- `src/Pfmea.Services/Models/ModelRestorePlanner.cs` — `Plan(target, master, current)`.
- `tests/Pfmea.Tests/PfmeaRowComparisonTests.cs`
- `tests/Pfmea.Tests/MasterlistRevisionDiffTests.cs`
- `tests/Pfmea.Tests/ModelRestorePlannerTests.cs`

Create (App, WPF):
- `src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml` (+ `.xaml.cs`).

Modify (App):
- `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs` — `RestoreModelRevision` + wire `Restore`.
- `src/Pfmea.App/ViewModels/MainViewModel.cs` — Part B propagation in `RestoreMasterlistRevision`.

---

## Task 1: `PfmeaRowComparison` (row content equality + changed columns)

**Files:**
- Create: `src/Pfmea.Services/Models/PfmeaRowComparison.cs`
- Test: `tests/Pfmea.Tests/PfmeaRowComparisonTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/Pfmea.Tests/PfmeaRowComparisonTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class PfmeaRowComparisonTests
{
    private static PfmeaRow Row(int idx, string failureMode) =>
        new() { SourceRowIndex = idx, FailureMode = failureMode };

    [Fact]
    public void IdenticalRows_NoChangedColumns_AndEqual()
    {
        var a = Row(1, "Open");
        var b = Row(1, "Open");
        PfmeaRowComparison.ChangedColumns(a, b).Should().BeEmpty();
        PfmeaRowComparison.RowsEqual(a, b).Should().BeTrue();
    }

    [Fact]
    public void SingleColumnChange_IsReportedByName()
    {
        var a = Row(1, "Open");
        var b = Row(1, "Short");
        PfmeaRowComparison.ChangedColumns(a, b).Should().Equal(nameof(PfmeaRow.FailureMode));
        PfmeaRowComparison.RowsEqual(a, b).Should().BeFalse();
    }

    [Fact]
    public void TagChange_IsDetected()
    {
        var a = new PfmeaRow { SourceRowIndex = 1, Tag = "General" };
        var b = new PfmeaRow { SourceRowIndex = 1, Tag = "Special" };
        PfmeaRowComparison.ChangedColumns(a, b).Should().Contain(nameof(PfmeaRow.Tag));
    }

    [Fact]
    public void NullAndBlank_AreTreatedEqual()
    {
        var a = new PfmeaRow { SourceRowIndex = 1, FailureMode = null };
        var b = new PfmeaRow { SourceRowIndex = 1, FailureMode = "   " };
        PfmeaRowComparison.RowsEqual(a, b).Should().BeTrue();
    }

    [Fact]
    public void RowListsEqual_DependsOnCountOrderAndContent()
    {
        var l1 = new[] { Row(1, "A"), Row(2, "B") };
        var l2 = new[] { Row(1, "A"), Row(2, "B") };
        var swapped = new[] { Row(2, "B"), Row(1, "A") };
        var shorter = new[] { Row(1, "A") };

        PfmeaRowComparison.RowListsEqual(l1, l2).Should().BeTrue();
        PfmeaRowComparison.RowListsEqual(l1, swapped).Should().BeFalse();
        PfmeaRowComparison.RowListsEqual(l1, shorter).Should().BeFalse();
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~PfmeaRowComparisonTests"`
Expected: FAIL — `PfmeaRowComparison` does not exist.

- [ ] **Step 3: Implement `PfmeaRowComparison`**

Create `src/Pfmea.Services/Models/PfmeaRowComparison.cs`:

```csharp
using System.Reflection;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Content comparison for <see cref="PfmeaRow"/>: which columns differ, and whole-row / row-list
/// equality. Compares every string column (reflected, so a new column is covered automatically) plus
/// the <see cref="PfmeaRow.SourceRowIndex"/>; null and blank are treated as equal. Used to decide
/// Masterlist-owned content drift in the restore logic.
/// </summary>
public static class PfmeaRowComparison
{
    private static readonly PropertyInfo[] StringProps =
        typeof(PfmeaRow).GetProperties()
            .Where(p => p.PropertyType == typeof(string) && p.CanRead)
            .OrderBy(p => p.MetadataToken)
            .ToArray();

    /// <summary>The names of the string columns whose (normalized) values differ between a and b.</summary>
    public static IReadOnlyList<string> ChangedColumns(PfmeaRow a, PfmeaRow b)
    {
        var changed = new List<string>();
        foreach (var p in StringProps)
        {
            var va = Norm((string?)p.GetValue(a));
            var vb = Norm((string?)p.GetValue(b));
            if (!string.Equals(va, vb, StringComparison.Ordinal))
                changed.Add(p.Name);
        }
        return changed;
    }

    /// <summary>True when two rows have the same SourceRowIndex and identical content in every column.</summary>
    public static bool RowsEqual(PfmeaRow a, PfmeaRow b) =>
        a.SourceRowIndex == b.SourceRowIndex && ChangedColumns(a, b).Count == 0;

    /// <summary>True when two row lists are equal element-by-element (count, order, content).</summary>
    public static bool RowListsEqual(IReadOnlyList<PfmeaRow> a, IReadOnlyList<PfmeaRow> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!RowsEqual(a[i], b[i])) return false;
        return true;
    }

    private static string Norm(string? s) => string.IsNullOrWhiteSpace(s) ? string.Empty : s;
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~PfmeaRowComparisonTests"`
Expected: PASS (5 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.Services/Models/PfmeaRowComparison.cs tests/Pfmea.Tests/PfmeaRowComparisonTests.cs
git commit -m "feat(models): PfmeaRow content comparison helper"
```

---

## Task 2: `MasterlistRevisionDiff` (changed / removed / added items)

**Files:**
- Create: `src/Pfmea.Services/Models/MasterlistRevisionDiff.cs`
- Test: `tests/Pfmea.Tests/MasterlistRevisionDiffTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/Pfmea.Tests/MasterlistRevisionDiffTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class MasterlistRevisionDiffTests
{
    private static PfmeaMasterList Ml(params (string code, string fm)[] smtItems)
    {
        var ml = new PfmeaMasterList { Customer = "M1" };
        foreach (var (code, fm) in smtItems)
        {
            var item = new ProcessItem { Code = code, Name = code };
            item.Rows.Add(new PfmeaRow { SourceRowIndex = 1, FailureMode = fm });
            ml.Sheets["SMT"].ProcessItems.Add(item);
        }
        return ml;
    }

    [Fact]
    public void ContentEdit_IsReportedAsChanged_CarryingTheTargetItem()
    {
        var current = Ml(("A10", "Open"));
        var target = Ml(("A10", "Short"));

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Changed.Should().ContainSingle();
        diff.Changed[0].Sheet.Should().Be("SMT");
        diff.Changed[0].TargetItem.Rows[0].FailureMode.Should().Be("Short");
        diff.Removed.Should().BeEmpty();
        diff.Added.Should().BeEmpty();
    }

    [Fact]
    public void ItemPresentNowButGoneInTarget_IsRemoved()
    {
        var current = Ml(("A10", "Open"), ("B20", "Open"));
        var target = Ml(("A10", "Open"));

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Removed.Should().ContainSingle().Which.Code.Should().Be("B20");
        diff.Changed.Should().BeEmpty();
    }

    [Fact]
    public void ItemAbsentNowButInTarget_IsAdded()
    {
        var current = Ml(("A10", "Open"));
        var target = Ml(("A10", "Open"), ("C30", "Open"));

        var diff = MasterlistRevisionDiff.Compute(current, target);

        diff.Added.Should().ContainSingle().Which.Code.Should().Be("C30");
        diff.Changed.Should().BeEmpty();
    }

    [Fact]
    public void Identical_YieldsNoDiff()
    {
        var diff = MasterlistRevisionDiff.Compute(Ml(("A10", "Open")), Ml(("A10", "Open")));
        diff.Changed.Should().BeEmpty();
        diff.Removed.Should().BeEmpty();
        diff.Added.Should().BeEmpty();
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~MasterlistRevisionDiffTests"`
Expected: FAIL — `MasterlistRevisionDiff` does not exist.

- [ ] **Step 3: Implement `MasterlistRevisionDiff`**

Create `src/Pfmea.Services/Models/MasterlistRevisionDiff.cs`:

```csharp
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>A process item present in both revisions whose content differs; carries the target version
/// (the content to propagate to models after a restore).</summary>
public sealed record MasterlistChangedItem(string Sheet, ProcessItem TargetItem);

/// <summary>A sheet+code reference to a process item.</summary>
public sealed record MasterlistItemRef(string Sheet, string Code);

/// <summary>What changes between the current Masterlist and a restore target.</summary>
public sealed record MasterlistDiff(
    IReadOnlyList<MasterlistChangedItem> Changed,
    IReadOnlyList<MasterlistItemRef> Removed,
    IReadOnlyList<MasterlistItemRef> Added);

/// <summary>
/// Diffs the current Masterlist against a restore-target revision, per process item (matched by Code
/// within a sheet): <c>Changed</c> = content differs (propagate the target version), <c>Removed</c> =
/// present now but gone in the target (remove from models), <c>Added</c> = absent now but in the target
/// (reported only — re-added items are not injected into existing models).
/// </summary>
public static class MasterlistRevisionDiff
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    public static MasterlistDiff Compute(PfmeaMasterList current, PfmeaMasterList target)
    {
        var changed = new List<MasterlistChangedItem>();
        var removed = new List<MasterlistItemRef>();
        var added = new List<MasterlistItemRef>();

        foreach (var key in SheetKeys)
        {
            var curItems = current.Sheets.TryGetValue(key, out var c) ? c.ProcessItems : new List<ProcessItem>();
            var tgtItems = target.Sheets.TryGetValue(key, out var t) ? t.ProcessItems : new List<ProcessItem>();

            foreach (var cur in curItems)
            {
                var tgt = tgtItems.FirstOrDefault(p => CodeEq(p.Code, cur.Code));
                if (tgt == null) { removed.Add(new MasterlistItemRef(key, cur.Code)); continue; }
                if (!string.Equals(cur.Name, tgt.Name, StringComparison.Ordinal) ||
                    !PfmeaRowComparison.RowListsEqual(cur.Rows, tgt.Rows))
                    changed.Add(new MasterlistChangedItem(key, tgt));
            }

            foreach (var tgt in tgtItems)
                if (!curItems.Any(p => CodeEq(p.Code, tgt.Code)))
                    added.Add(new MasterlistItemRef(key, tgt.Code));
        }

        return new MasterlistDiff(changed, removed, added);
    }

    private static bool CodeEq(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~MasterlistRevisionDiffTests"`
Expected: PASS (4 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.Services/Models/MasterlistRevisionDiff.cs tests/Pfmea.Tests/MasterlistRevisionDiffTests.cs
git commit -m "feat(models): MasterlistRevisionDiff for restore propagation"
```

---

## Task 3: `ModelRestorePlanner` (partial restore + conflict detail)

**Files:**
- Create: `src/Pfmea.Services/Models/ModelRestorePlan.cs`
- Create: `src/Pfmea.Services/Models/ModelRestorePlanner.cs`
- Test: `tests/Pfmea.Tests/ModelRestorePlannerTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/Pfmea.Tests/ModelRestorePlannerTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;
using Xunit;

namespace Pfmea.Tests;

public class ModelRestorePlannerTests
{
    // Build a single-SMT-item master list. rows = (sourceIndex, failureMode, tag).
    private static PfmeaMasterList One(string code, params (int idx, string fm, string tag)[] rows)
    {
        var ml = new PfmeaMasterList { Customer = "M1" };
        var item = new ProcessItem { Code = code, Name = code };
        foreach (var (idx, fm, tag) in rows)
            item.Rows.Add(new PfmeaRow { SourceRowIndex = idx, FailureMode = fm, Tag = tag });
        ml.Sheets["SMT"].ProcessItems.Add(item);
        return ml;
    }

    private static ProcessItem Smt(PfmeaMasterList ml) => ml.Sheets["SMT"].ProcessItems.Single();

    [Fact]
    public void OrderOnlyChange_RevertsWithNoConflicts()
    {
        var master = One("A10", (1, "Open", "General"), (2, "Short", "Special"));
        var current = One("A10", (1, "Open", "General"), (2, "Short", "Special"));
        // target = same content, different row order (model-local reorder).
        var target = One("A10", (2, "Short", "Special"), (1, "Open", "General"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.AnyConflicts.Should().BeFalse();
        plan.RevertedItems.Should().ContainSingle().Which.Should().Contain("A10");
        Smt(plan.Result).Rows.Select(r => r.SourceRowIndex).Should().Equal(2, 1);
    }

    [Fact]
    public void MasterlistContentEdit_ConflictsAndKeepsCurrent()
    {
        // Masterlist changed the failure mode of row 1 after the snapshot.
        var master = One("A10", (1, "Short", "General"));
        var current = One("A10", (1, "Short", "General")); // model already took the new content
        var target = One("A10", (1, "Open", "General"));   // old snapshot has old content

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.RevertedItems.Should().BeEmpty();
        plan.Conflicts.Should().ContainSingle();
        var conflict = plan.Conflicts[0];
        conflict.Code.Should().Be("A10");
        conflict.Rows.Should().ContainSingle();
        conflict.Rows[0].Reason.Should().Be("content changed");
        conflict.Rows[0].ChangedColumns.Should().Contain(nameof(PfmeaRow.FailureMode));
        // result keeps the CURRENT content, not the old snapshot's.
        Smt(plan.Result).Rows[0].FailureMode.Should().Be("Short");
    }

    [Fact]
    public void MasterlistDeletedRow_ConflictsWithReason()
    {
        var master = One("A10", (1, "Open", "General"));               // row 2 deleted in Masterlist
        var current = One("A10", (1, "Open", "General"));
        var target = One("A10", (1, "Open", "General"), (2, "Short", "Special"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.Conflicts.Should().ContainSingle();
        plan.Conflicts[0].Rows.Should().Contain(r => r.Reason == "removed in Masterlist");
    }

    [Fact]
    public void NewMandatoryRowInMasterlist_ConflictsWithReason()
    {
        var master = One("A10", (1, "Open", "General"), (2, "New", "General")); // new General row added
        var current = One("A10", (1, "Open", "General"), (2, "New", "General"));
        var target = One("A10", (1, "Open", "General"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.Conflicts.Should().ContainSingle();
        plan.Conflicts[0].Rows.Should().Contain(r => r.Reason == "new mandatory row in Masterlist");
    }

    [Fact]
    public void ItemOnlyInCurrent_IsKept()
    {
        var master = new PfmeaMasterList { Customer = "M1" };
        foreach (var code in new[] { "A10", "B20" })
        {
            var it = new ProcessItem { Code = code, Name = code };
            it.Rows.Add(new PfmeaRow { SourceRowIndex = 1, FailureMode = "Open", Tag = "General" });
            master.Sheets["SMT"].ProcessItems.Add(it);
        }
        var current = One("A10", (1, "Open", "General"));
        current.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "B20", Name = "B20",
            Rows = { new PfmeaRow { SourceRowIndex = 1, FailureMode = "Open", Tag = "General" } } });
        var target = One("A10", (1, "Open", "General")); // target has no B20

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.Result.Sheets["SMT"].ProcessItems.Select(p => p.Code).Should().Contain("B20");
    }

    [Fact]
    public void TargetEqualsCurrent_NothingReverted_NoConflicts()
    {
        var master = One("A10", (1, "Open", "General"));
        var current = One("A10", (1, "Open", "General"));
        var target = One("A10", (1, "Open", "General"));

        var plan = ModelRestorePlanner.Plan(target, master, current);

        plan.AnyReverted.Should().BeFalse();
        plan.AnyConflicts.Should().BeFalse();
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelRestorePlannerTests"`
Expected: FAIL — `ModelRestorePlanner` / `ModelRestorePlan` do not exist.

- [ ] **Step 3: Implement the plan records**

Create `src/Pfmea.Services/Models/ModelRestorePlan.cs`:

```csharp
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>One differing row inside a conflicting process item. <see cref="ChangedColumns"/> is filled
/// for the "content changed" reason; empty for structural reasons.</summary>
public sealed record RestoreRowDiff(int SourceRowIndex, string RowLabel, IReadOnlyList<string> ChangedColumns, string Reason);

/// <summary>A process item that cannot be reverted because the Masterlist owns drifted content/structure.</summary>
public sealed record RestoreConflict(string Sheet, string Code, string Name, IReadOnlyList<RestoreRowDiff> Rows);

/// <summary>
/// The outcome of analysing a model restore: the model to save (<see cref="Result"/>), which process
/// items will actually revert, and which conflict with the current Masterlist (kept at current).
/// </summary>
public sealed record ModelRestorePlan(
    PfmeaMasterList Result,
    IReadOnlyList<string> RevertedItems,
    IReadOnlyList<RestoreConflict> Conflicts)
{
    public bool AnyReverted => RevertedItems.Count > 0;
    public bool AnyConflicts => Conflicts.Count > 0;
}
```

- [ ] **Step 4: Implement `ModelRestorePlanner`**

Create `src/Pfmea.Services/Models/ModelRestorePlanner.cs`:

```csharp
using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Models;

/// <summary>
/// Plans a partial, content-protected model restore. A process item in the restore target reverts only
/// when reconciling it against the current Masterlist is a no-op (its content already matches — it
/// differs only in Special-row selection / order). Otherwise it conflicts (Masterlist content/structure
/// drift) and the current model's version is kept. Items present only in the current model are kept too.
/// Reuses the tested <see cref="ModelReconciler"/> and <see cref="PfmeaRowComparison"/>.
/// </summary>
public static class ModelRestorePlanner
{
    private static readonly string[] SheetKeys = { "SMT", "BE", "Shipping" };

    public static ModelRestorePlan Plan(PfmeaMasterList target, PfmeaMasterList master, PfmeaMasterList current)
    {
        var result = Clone(target);
        var reverted = new List<string>();
        var conflicts = new List<RestoreConflict>();

        foreach (var key in SheetKeys)
        {
            if (!result.Sheets.TryGetValue(key, out var resultSheet)) continue;
            var targetItems = target.Sheets.TryGetValue(key, out var ts) ? ts.ProcessItems : new List<ProcessItem>();
            var masterItems = master.Sheets.TryGetValue(key, out var ms) ? ms.ProcessItems : new List<ProcessItem>();
            var currentItems = current.Sheets.TryGetValue(key, out var cs) ? cs.ProcessItems : new List<ProcessItem>();

            var assembled = new List<ProcessItem>();

            foreach (var targetItem in targetItems)
            {
                var masterItem = masterItems.FirstOrDefault(p => CodeEq(p.Code, targetItem.Code));
                var currentItem = currentItems.FirstOrDefault(p => CodeEq(p.Code, targetItem.Code));

                if (masterItem == null)
                {
                    conflicts.Add(new RestoreConflict(key, targetItem.Code, targetItem.Name,
                        new[] { new RestoreRowDiff(0, targetItem.Name, Array.Empty<string>(), "item removed in Masterlist") }));
                    if (currentItem != null) assembled.Add(Clone(currentItem));
                    continue;
                }

                var reconciled = ModelReconciler.Reconcile(targetItem, masterItem);
                if (PfmeaRowComparison.RowListsEqual(reconciled, targetItem.Rows))
                {
                    assembled.Add(Clone(targetItem)); // allowed — revert to the snapshot's selection/order
                    if (currentItem == null || !ItemRowsEqual(targetItem, currentItem))
                        reverted.Add($"{key} • {targetItem.Code}");
                }
                else
                {
                    conflicts.Add(new RestoreConflict(key, targetItem.Code, targetItem.Name,
                        DiffRows(targetItem, masterItem)));
                    if (currentItem != null) assembled.Add(Clone(currentItem)); // keep current content
                }
            }

            // Process items the current model has but the snapshot doesn't (added later) are kept.
            foreach (var currentItem in currentItems)
                if (!targetItems.Any(p => CodeEq(p.Code, currentItem.Code)))
                    assembled.Add(Clone(currentItem));

            resultSheet.ProcessItems = assembled;
        }

        return new ModelRestorePlan(result, reverted, conflicts);
    }

    private static IReadOnlyList<RestoreRowDiff> DiffRows(ProcessItem targetItem, ProcessItem masterItem)
    {
        var byIndex = new Dictionary<int, Queue<PfmeaRow>>();
        foreach (var mr in masterItem.Rows)
        {
            if (!byIndex.TryGetValue(mr.SourceRowIndex, out var q))
                byIndex[mr.SourceRowIndex] = q = new Queue<PfmeaRow>();
            q.Enqueue(mr);
        }

        var consumed = new HashSet<PfmeaRow>(ReferenceEqualityComparer.Instance);
        var diffs = new List<RestoreRowDiff>();

        foreach (var tr in targetItem.Rows)
        {
            if (byIndex.TryGetValue(tr.SourceRowIndex, out var q) && q.Count > 0)
            {
                var mr = q.Dequeue();
                consumed.Add(mr);
                var changed = PfmeaRowComparison.ChangedColumns(tr, mr);
                if (changed.Count > 0)
                    diffs.Add(new RestoreRowDiff(tr.SourceRowIndex, Label(tr), changed, "content changed"));
            }
            else
            {
                diffs.Add(new RestoreRowDiff(tr.SourceRowIndex, Label(tr), Array.Empty<string>(), "removed in Masterlist"));
            }
        }

        foreach (var mr in masterItem.Rows)
        {
            if (consumed.Contains(mr)) continue;
            if (IsGeneral(mr))
                diffs.Add(new RestoreRowDiff(mr.SourceRowIndex, Label(mr), Array.Empty<string>(), "new mandatory row in Masterlist"));
        }

        return diffs;
    }

    private static bool ItemRowsEqual(ProcessItem a, ProcessItem b) =>
        string.Equals(a.Name, b.Name, StringComparison.Ordinal) &&
        PfmeaRowComparison.RowListsEqual(a.Rows, b.Rows);

    private static bool IsGeneral(PfmeaRow row) =>
        string.IsNullOrWhiteSpace(row.Tag) ||
        string.Equals(row.Tag.Trim(), "General", StringComparison.OrdinalIgnoreCase);

    private static string Label(PfmeaRow r) =>
        FirstNonEmpty(r.ProcessStep, r.ProcessWorkElement, r.FailureMode) ?? $"row @{r.SourceRowIndex}";

    private static string? FirstNonEmpty(params string?[] vals) =>
        vals.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static bool CodeEq(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelRestorePlannerTests"`
Expected: PASS (6 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Pfmea.Services/Models/ModelRestorePlan.cs src/Pfmea.Services/Models/ModelRestorePlanner.cs tests/Pfmea.Tests/ModelRestorePlannerTests.cs
git commit -m "feat(models): ModelRestorePlanner partial content-protected restore"
```

---

## Task 4: `RestoreConflictsDialog` (WPF)

No unit tests (WPF view layer). Verify with `dotnet build`. New file only; nothing references it yet, so it compiles standalone.

**Files:**
- Create: `src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml`
- Create: `src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml.cs`

- [ ] **Step 1: Create `RestoreConflictsDialog.xaml`**

Create `src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml`:

```xml
<Window x:Class="Pfmea.App.Views.Dialogs.RestoreConflictsDialog"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
        mc:Ignorable="d"
        Title="Some Items Differ From the Masterlist"
        Width="600" Height="520"
        MinWidth="480" MinHeight="360"
        WindowStartupLocation="CenterOwner"
        Background="{DynamicResource Bg}"
        FontFamily="{StaticResource Font.Sans}"
        FontSize="13"
        UseLayoutRounding="True"
        SnapsToDevicePixels="True"
        TextOptions.TextFormattingMode="Display"
        TextOptions.TextRenderingMode="ClearType">
    <Grid Margin="24">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="4"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="12"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="10"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="16"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <TextBlock Grid.Row="0" Style="{StaticResource T.SectionLabel}" Text="RESTORE"/>
        <TextBlock Grid.Row="2" Style="{StaticResource T.Display}" Text="Some items differ from the Masterlist"/>
        <TextBlock Grid.Row="4" x:Name="HeadlineText" Style="{StaticResource T.Helper}" TextWrapping="Wrap"/>

        <Border Grid.Row="6"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="1" CornerRadius="8">
            <ScrollViewer VerticalScrollBarVisibility="Auto" Padding="12,8">
                <ItemsControl x:Name="ConflictsList"/>
            </ScrollViewer>
        </Border>

        <StackPanel Grid.Row="8" Orientation="Horizontal" HorizontalAlignment="Right">
            <Button Style="{StaticResource Btn.Default}" Content="Cancel"
                    IsCancel="True" Click="OnCancelClick" Margin="0,0,8,0"/>
            <Button Style="{StaticResource Btn.Primary}" Content="Proceed"
                    IsDefault="True" Click="OnProceedClick"/>
        </StackPanel>
    </Grid>
</Window>
```

- [ ] **Step 2: Create `RestoreConflictsDialog.xaml.cs`**

Create `src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml.cs`:

```csharp
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pfmea.Services.Models;

namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// Shown before a model restore when some process items would revert Masterlist-owned content. Lists each
/// conflicting item and its differing rows/columns. Proceed = restore the allowed items and keep the
/// conflicting ones at their current version; Cancel = abort.
/// </summary>
public partial class RestoreConflictsDialog : Window
{
    public RestoreConflictsDialog(string modelName, int revisionNumber, ModelRestorePlan plan)
    {
        InitializeComponent();

        HeadlineText.Text =
            $"Restoring “{modelName}” to Rev {revisionNumber:000} will revert {plan.RevertedItems.Count} " +
            $"process item(s). The {plan.Conflicts.Count} item(s) below changed in the Masterlist since then and " +
            "will be KEPT at their current version (not reverted):";

        foreach (var conflict in plan.Conflicts)
        {
            ConflictsList.Items.Add(new TextBlock
            {
                Text = $"{conflict.Sheet}  •  {conflict.Code}  {conflict.Name}",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 2),
            });

            foreach (var row in conflict.Rows)
            {
                var detail = row.ChangedColumns.Count > 0
                    ? $"{row.Reason} ({string.Join(", ", row.ChangedColumns)})"
                    : row.Reason;
                ConflictsList.Items.Add(new TextBlock
                {
                    Text = $"–  {row.RowLabel}: {detail}",
                    Foreground = (Brush)FindResource("Ink2"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16, 0, 0, 0),
                });
            }
        }
    }

    private void OnProceedClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
```

- [ ] **Step 3: Build to verify it compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded (0 errors). (MSB3021/MSB3027 copy locks = app running, not a code defect.)

- [ ] **Step 4: Commit**

```bash
git add "src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml" "src/Pfmea.App/Views/Dialogs/RestoreConflictsDialog.xaml.cs"
git commit -m "feat(history): RestoreConflictsDialog for model restore"
```

---

## Task 5: Enable model Restore (wire `ModelsTabViewModel`)

No unit tests (WPF VM; logic is covered by Task 3). Verify with `dotnet build` + full `dotnet test`.

**Files:**
- Modify: `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`

- [ ] **Step 1: Add the restore method and wire the context**

In `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`, find the `History()` method's `RevisionHistoryContext` initializer and change the `Restore` line from `Restore = null,` (with its comment) to:

```csharp
            Restore = n => RestoreModelRevision(customer, modelName, n),
```

Then add this method immediately after `History()`:

```csharp
    /// <summary>
    /// Restores a model to an earlier revision, partial + content-protected: process items whose only
    /// difference from the current Masterlist is Special-row selection/order revert; items whose content
    /// the Masterlist has since changed are shown (RestoreConflictsDialog) and kept at their current
    /// version. Returns true when a restore was saved (so the history window closes).
    /// </summary>
    private bool RestoreModelRevision(string customer, string modelName, int number)
    {
        var target = _history.LoadModelRevision(customer, modelName, number);
        if (target == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var masterlist = LoadMasterlist();
        if (masterlist == null)
        {
            MessageBox.Show(
                "Restoring a model needs the customer's Masterlist (to protect its content), but it was not found.",
                "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var loadCurrent = _models.LoadModel(customer, modelName);
        if (!loadCurrent.IsSuccess || loadCurrent.Value == null)
        {
            MessageBox.Show(loadCurrent.ErrorMessage ?? "Could not load the model.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var plan = ModelRestorePlanner.Plan(target, masterlist, loadCurrent.Value);

        if (!plan.AnyReverted && !plan.AnyConflicts)
        {
            MessageBox.Show("This is already the latest revision — nothing to restore.",
                "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (plan.AnyConflicts)
        {
            var dlg = new Pfmea.App.Views.Dialogs.RestoreConflictsDialog(modelName, number, plan)
            {
                Owner = Application.Current?.MainWindow
            };
            if (dlg.ShowDialog() != true) return false;
        }
        else
        {
            var confirm = MessageBox.Show(
                $"Restore “{modelName}” to Rev {number:000}? This reverts {plan.RevertedItems.Count} process item(s).",
                "Restore Revision", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.OK) return false;
        }

        if (_models.IsModelXlsxLocked(customer, modelName))
        {
            MessageBox.Show(
                "The model's Excel file is currently open.\nPlease close it before restoring.",
                "Excel File Locked", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var details = plan.AnyConflicts
            ? $"{plan.RevertedItems.Count} item(s) reverted; kept current: {string.Join(", ", plan.Conflicts.Select(c => c.Code))}"
            : $"{plan.RevertedItems.Count} item(s) reverted";

        var save = _models.SaveModel(customer, modelName, MasterlistXlsxPath(masterlist), plan.Result,
            new AuditContext("Restore Revision", modelName, details));
        if (!save.IsSuccess)
        {
            MessageBox.Show(save.ErrorMessage ?? "Restore failed.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        Refresh();
        return true;
    }
```

`ModelsTabViewModel` already imports `Pfmea.Services.Models` (for `ModelRestorePlanner`), `Pfmea.Services.Revisions` (for `AuditContext`), `System.Linq`, and `System.Windows`. If the build reports `Select`/`string.Join` or `Application` missing, add `using System.Linq;` / `using System.Windows;`.

- [ ] **Step 2: Build**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded (0 errors).

- [ ] **Step 3: Run the full test suite (no Services regressions)**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: PASS (existing + the 15 new tests from Tasks 1–3).

- [ ] **Step 4: Commit**

```bash
git add src/Pfmea.App/ViewModels/ModelsTabViewModel.cs
git commit -m "feat(history): enable content-protected model restore"
```

---

## Task 6: Masterlist restore propagates to impacted models (`MainViewModel`)

No unit tests (WPF VM; the diff logic is covered by Task 2). Verify with `dotnet build` + full `dotnet test`.

**Files:**
- Modify: `src/Pfmea.App/ViewModels/MainViewModel.cs`

- [ ] **Step 1: Replace `RestoreMasterlistRevision`**

In `src/Pfmea.App/ViewModels/MainViewModel.cs`, replace the entire existing `RestoreMasterlistRevision(string customer, int number)` method with:

```csharp
    /// <summary>
    /// Restores the Masterlist to an earlier revision, then reverts impacted models to match (reusing the
    /// edit-propagation path). All confirmation — including the model-impact dialog — happens before any
    /// write, so Cancel is always clean. Returns true when a restore happened (so the history window closes).
    /// </summary>
    private bool RestoreMasterlistRevision(string customer, int number)
    {
        var confirm = MessageBox.Show(
            $"Restore the Masterlist to Rev {number:000}?\n\n" +
            "This overwrites the current Masterlist data and records a new revision.\n" +
            "Models that use changed process items will be updated to match.",
            "Restore Revision",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return false;

        var target = _history.LoadMasterlistRevision(customer, number);
        if (target == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        // Work out which models the restore would touch (before writing anything) and confirm.
        var diff = _currentMasterList != null
            ? MasterlistRevisionDiff.Compute(_currentMasterList, target)
            : new MasterlistDiff(Array.Empty<MasterlistChangedItem>(), Array.Empty<MasterlistItemRef>(), Array.Empty<MasterlistItemRef>());

        var affected = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ch in diff.Changed)
            foreach (var m in _modelService.FindModelsUsingProcessItem(customer, ch.Sheet, ch.TargetItem.Code))
                affected.Add(m);
        foreach (var rm in diff.Removed)
            foreach (var m in _modelService.FindModelsUsingProcessItem(customer, rm.Sheet, rm.Code))
                affected.Add(m);

        if (affected.Count > 0 &&
            !ConfirmModelImpact(affected.ToList(),
                $"the Masterlist being restored to Rev {number:000} (they will be updated to match)"))
            return false;

        if (IsXlsxLockedWarn()) return false;

        var res = _history.RestoreMasterlistRevision(customer, number, Environment.UserName);
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Restore failed.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (!res.Value!.Changed)
        {
            MessageBox.Show("This is already the latest revision.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var reload = _repo.Load(customer);
        if (!reload.IsSuccess)
        {
            MessageBox.Show(
                $"The Masterlist was restored on disk, but reloading it failed: {reload.ErrorMessage}\n\n" +
                "Reopen the customer to refresh the view.",
                "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Warning);
            RunSyncCheck();
            return true;
        }
        BindMasterList(reload.Value!);

        var xlsxRel = _currentMasterList?.Metadata.LinkedXlsxRelativePath;
        if (!string.IsNullOrWhiteSpace(xlsxRel))
        {
            var xlsxPath = _pathContext.Paths.ResolveXlsx(customer, xlsxRel);
            if (File.Exists(xlsxPath))
            {
                var writeRes = _writer.Write(_currentMasterList!, xlsxPath);
                if (!writeRes.IsSuccess)
                    StatusMessage = $"Excel update failed: {writeRes.ErrorMessage}";
            }
        }

        // Propagate the restored content into the affected models (now that the live Masterlist == target).
        var masterlistXlsx = ResolveMasterlistXlsx();
        int updated = 0;
        var failures = new List<string>();
        foreach (var ch in diff.Changed)
        {
            var summary = _modelService.PropagateProcessItem(customer, ch.Sheet, ch.TargetItem, masterlistXlsx);
            updated += summary.Updated;
            failures.AddRange(summary.Failures);
        }
        foreach (var rm in diff.Removed)
        {
            var summary = _modelService.RemoveProcessItemFromModels(customer, rm.Sheet, rm.Code, masterlistXlsx);
            updated += summary.Updated;
            failures.AddRange(summary.Failures);
        }

        RunSyncCheck();
        StatusMessage =
            $"Restored Masterlist to Rev {number:000} (saved as Rev {res.Value.NewRevisionNumber:000}); updated {updated} model(s).";
        if (diff.Added.Count > 0)
            StatusMessage += $"  Re-added to the Masterlist (not added to models): {string.Join(", ", diff.Added.Select(a => a.Code))}.";
        if (failures.Count > 0)
            MessageBox.Show(
                "Some models could not be updated:\n\n - " + string.Join("\n - ", failures) +
                "\n\nIf a model's Excel file is open, close it and reconcile it from the Models page.",
                "Model Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }
```

`MainViewModel` already imports `Pfmea.Services.Models`, `Pfmea.Services.Revisions`, `System.IO`, `System.Windows`, `System.Linq`. If the build reports `SortedSet`/`StringComparer` missing, add `using System.Collections.Generic;`.

- [ ] **Step 2: Build**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded (0 errors).

- [ ] **Step 3: Run the full test suite**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: PASS (no regressions).

- [ ] **Step 4: Commit**

```bash
git add src/Pfmea.App/ViewModels/MainViewModel.cs
git commit -m "feat(history): masterlist restore propagates to impacted models"
```

---

## Task 7: Final verification

**Files:** none (verification only).

- [ ] **Step 1: Clean build**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded, 0 errors, 0 new warnings.

- [ ] **Step 2: Full test run**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: All pass (prior 150 + 15 new = 165; the exact prior count may differ — the point is zero failures).

- [ ] **Step 3: Manual smoke test (app running)**

- Model → History → **Restore** segment is now **enabled**.
  - Restore a revision that differs only by row order / Special selection → applies, no conflict dialog, success message shows N reverted.
  - Make a Masterlist edit to a process item used by a model (Apply), then try to restore that model to a pre-edit revision → the **conflicts dialog** lists that item with the changed columns; Proceed keeps it at current and reverts the rest; Cancel aborts.
  - Restore the Current revision → "already the latest revision — nothing to restore."
- Masterlist → History → Restore an older revision that changed a process item used by models → the **model-impact dialog** lists those models; Proceed restores the Masterlist and updates the models; the status bar reports `updated N model(s)`. Cancel writes nothing.

- [ ] **Step 4: Complete the branch**

Announce: "I'm using the finishing-a-development-branch skill to complete this work." Then use **superpowers:finishing-a-development-branch**.

---

## Notes for the implementer

- **Do not** run `git add -A`. Each commit lists its exact files. Append `Co-Authored-By: Claude Opus 4.8 <noreply@anthropic.com>` to each commit message body.
- All decision logic is in `Pfmea.Services.Models` and unit-tested (Tasks 1–3). The WPF tasks (4–6) are thin and verified by build + smoke test, since `Pfmea.Tests` cannot reference the app.
- The model restore intentionally produces a mixed result when there are conflicts; the dialog + audit detail make that explicit.
- Masterlist restore now propagates (reverses the earlier "don't touch models" decision), by request.
```
