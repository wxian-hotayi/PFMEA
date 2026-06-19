# Model Restore (content-protected) + Masterlist-Restore Propagation — Design

**Date:** 2026-06-08
**Status:** Approved (proceeding directly to plan)
**Branch:** `feature/masterlist-driven-model-rebuild`

## Goal

Two related capabilities, unified by one principle — **the Masterlist owns row content; a model owns
which optional (Special) rows it includes and their order:**

- **Part A — Model Restore (partial, content-protected):** enable Restore in the model Revision History,
  but only let it revert *model-local* changes (Special-row add/delete, row/process-item order). Any
  process item whose content would be reverted away from the **current Masterlist** is shown to the user
  (row-by-row, column-by-column) and skipped unless they proceed.
- **Part B — Masterlist Restore propagates to models:** when the Masterlist is restored to an older
  revision, the impacted models are reverted to match too (reusing the existing edit-propagation path),
  instead of leaving them drifted.

## Background (current state)

- A model and the Masterlist are both `PfmeaMasterList` (Sheets `SMT`/`BE`/`Shipping`, each a list of
  `ProcessItem` with `Code`, `Name`, `Rows`). A `PfmeaRow` has `SourceRowIndex` (identity linking a model
  row to its Masterlist source), `Tag` (General = mandatory/auto-included, Special = optional/user-picked),
  and ~35 content columns.
- A model's row **content** is never edited locally — it always comes from the Masterlist. The model's only
  local freedoms are *which Special rows are included* and *ordering*.
- `ModelReconciler.Reconcile(modelItem, masterItem)` is the tested "least-destructive" merge: walk the
  model's rows in order, replace each with the Masterlist's current content (matched by `SourceRowIndex`),
  drop rows the Masterlist deleted, append new General rows. Model order + Special selection preserved.
- `IModelService` already exposes `FindModelsUsingProcessItem`, `PropagateProcessItem` (reconcile + save
  each affected model), and `RemoveProcessItemFromModels`. Masterlist edits in `MainViewModel`
  (`PersistProcessItemRows`, `DeleteProcessItemFromSheet`) call these after a `ConfirmModelImpact` dialog.
- `IHistoryService.RestoreMasterlistRevision(customer, n, user)` writes the live Masterlist JSON, records a
  new revision, and audits "Restore Revision". `MainViewModel.RestoreMasterlistRevision` wraps it with
  confirm + Excel-lock guard + reload/rebind + Excel write-through — but **does not touch models**.
- The model Revision History (`ModelsTabViewModel.History`) currently builds its `RevisionHistoryContext`
  with `Restore = null`, so the Restore segment is greyed.

## Part A — Model Restore (partial, content-protected)

### The allowed/conflicting rule (per process item)

Comparison is column-by-column at the row level, but the **unit that is reverted or skipped is a whole
process item**. Given the restore-target revision (`target`), the current Masterlist (`master`), and the
current model (`current`):

For each process item `T` in `target` (per sheet):
1. Find `M` = the process item in `master` with the same `Code` (same sheet). If none → **CONFLICTING**
   (the Masterlist no longer has this item, so its content can't be validated).
2. Else compute `reconciled = ModelReconciler.Reconcile(T, M)`. If `reconciled` deep-equals `T.Rows`
   → **ALLOWED** (the target's content already matches the current Masterlist; it differs only in
   Special-row selection/order). Otherwise → **CONFLICTING** (reconcile would change content, drop a
   Masterlist-deleted row, or append a new General row — i.e. Masterlist-owned drift).

Deep row equality = equality across all `PfmeaRow` content columns **and** `Tag` (everything `Reconcile`
could change), ignoring nothing that the Masterlist owns. `SourceRowIndex` participates in matching.

### Building the restored model (per sheet)

- Base = the restore-target's structure (its process-item set, order, and each item's old rows).
- For each **CONFLICTING** item, substitute the **current model's** version of that item (so its
  Masterlist-owned content is *not* reverted). If `current` no longer has it, it is left out.
- Process items present in `current` but **not** in `target` (added after the revision) are **kept**
  (conservative — restore never silently deletes current work); they are appended after the target's items.
- `Cover` and any non-conflicting items revert to the target.

The result is saved via `IModelService.SaveModel(..., AuditContext("Restore Revision", model, details))`,
which records a model revision snapshot and regenerates the Excel.

### Pure analysis type (testable)

`ModelRestorePlanner.Plan(target, master, current)` → `ModelRestorePlan`:
- `RevertedItems`: `IReadOnlyList<string>` (sheet • Code) that will revert.
- `Conflicts`: `IReadOnlyList<RestoreConflict>` where
  `RestoreConflict(string Sheet, string Code, string Name, IReadOnlyList<RestoreRowDiff> Rows)` and
  `RestoreRowDiff(int SourceRowIndex, string RowLabel, IReadOnlyList<string> ChangedColumns, string Reason)`
  with `Reason` ∈ {`"content changed"`, `"removed in Masterlist"`, `"item removed in Masterlist"`,
  `"new mandatory row in Masterlist"`}.
- `Result`: the assembled `PfmeaMasterList` to save when the user proceeds.
- `AnyReverted` / `AnyConflicts` convenience flags.

`RowLabel` is a short human identifier built from the row (first non-empty of ProcessStep /
ProcessWorkElement / FailureMode, else `Rev row #index`).

### UI flow (model Restore)

1. Model Revision History → Restore mode → tick one revision → **Restore**.
2. If the chosen revision's content already equals the live model → "This is already the latest
   revision." (reuse the existing guard).
3. Build the `ModelRestorePlan`.
   - **No conflicts:** the standard confirm dialog ("Restore <model> to Rev NNN?") → proceed.
   - **Conflicts exist:** a new **Restore Conflicts dialog** lists each conflicting process item and, under
     it, the differing rows with their changed columns and reason. Buttons: **Proceed** (revert the allowed
     items; keep the conflicting items at their current version) / **Cancel** (abort, nothing written).
4. On proceed, save the plan's `Result` model; success status:
   `"Restored <model> to Rev NNN. {reverted} item(s) reverted{; kept current: list}."`
5. The model Revision History `RevisionHistoryContext.Restore` is wired (no longer null), so the segment
   is enabled and behaves like the Masterlist's.

## Part B — Masterlist Restore propagates to impacted models

### Masterlist revision diff (testable)

`MasterlistRevisionDiff.Compute(current, target)` → `MasterlistDiff`:
- `Changed`: `IReadOnlyList<(string Sheet, ProcessItem TargetItem)>` — items present in both whose rows
  differ (content edited by the restore); carry the **target** version (what to propagate).
- `Removed`: `IReadOnlyList<(string Sheet, string Code)>` — items present in `current` but absent in
  `target` (the restore removes them).
- `Added`: `IReadOnlyList<(string Sheet, string Code)>` — items absent in `current`, present in `target`
  (re-added by the restore) — reported only; not auto-injected into models.

"Rows differ" = the two items' row lists are not deep-equal (same content-column + Tag comparison as Part A).

### UI flow (Masterlist Restore) — all confirmation before any write

1. Masterlist Revision History → Restore → tick one → **Restore**. Existing "Restore to Rev NNN?" confirm.
2. Compute `MasterlistRevisionDiff` between the **current** Masterlist and the **restore-target**. From
   `Changed` ∪ `Removed`, gather affected models via `FindModelsUsingProcessItem` (dedup).
3. If any models are affected → existing **`ConfirmModelImpact`** dialog ("These models will also be updated
   to match Rev NNN: …"). **Cancel aborts the whole restore** (nothing written). Proceed continues.
4. `IHistoryService.RestoreMasterlistRevision` writes the Masterlist JSON (+ revision + audit) → reload →
   `BindMasterList` → Excel write-through (existing steps).
5. Propagate to models, reusing existing methods against the now-restored Masterlist:
   - For each `Changed` item → `PropagateProcessItem(customer, sheet, restoredItem, masterlistXlsx)`.
   - For each `Removed` item → `RemoveProcessItemFromModels(customer, sheet, code, masterlistXlsx)`.
   Each affected model is saved (its own model revision recorded) and its Excel regenerated.
6. Report: `"Restored Masterlist to Rev NNN; updated N model(s)."` plus any propagation failures via the
   existing `ReportPropagation` warning. `Added` items are mentioned as "re-added to the Masterlist; not
   added to existing models."

## Components

**`Pfmea.Services` (pure, unit-tested):**
- `Pfmea.Services.Models.ModelRestorePlan`, `RestoreConflict`, `RestoreRowDiff` (records).
- `Pfmea.Services.Models.ModelRestorePlanner` — `Plan(target, master, current)`; reuses `ModelReconciler`
  and a shared row-equality helper.
- `Pfmea.Services.Models.MasterlistRevisionDiff` + `MasterlistDiff` — `Compute(current, target)`.
- A shared `PfmeaRowComparison.RowsEqual(a, b)` / `ChangedColumns(a, b)` helper (content columns + Tag),
  used by both Part A and Part B (DRY; also keeps the column list in one place).
- `IModelService.RestoreModelRevision(customer, modelName, number)` is **not** added; the App composes
  existing `LoadModelRevision` + `SaveModel`. (Planner is pure; saving stays in the service via `SaveModel`.)

**`Pfmea.App` (WPF, thin):**
- `Views/Dialogs/RestoreConflictsDialog.xaml(.cs)` + a small VM — lists conflicts (item → rows → columns),
  Proceed/Cancel. Modeled on `ModelImpactDialog`.
- `ModelsTabViewModel`: a `RestoreModelRevision(customer, modelName, number)` method (analyze → dialog →
  save plan) wired into the model `RevisionHistoryContext.Restore` (replaces `null`).
- `MainViewModel.RestoreMasterlistRevision`: extend with the pre-write diff + `ConfirmModelImpact` + post-
  restore propagation (Part B).

## Testing

`Pfmea.Tests` (Services only):
- `ModelRestorePlannerTests`: order-only change ⇒ all reverted, no conflicts; a Masterlist content edit on
  a used item ⇒ that item conflicts (lists changed columns) and is kept current while others revert;
  Masterlist-deleted row / deleted item / new General row ⇒ conflict with the right reason; item only in
  current (not target) ⇒ kept; "already latest" (target == current) ⇒ nothing reverted, no conflicts.
- `MasterlistRevisionDiffTests`: content edit ⇒ Changed; item removed by restore ⇒ Removed; item re-added
  ⇒ Added; identical ⇒ all empty.
- `PfmeaRowComparisonTests`: equal rows ⇒ no changed columns; a single column change ⇒ exactly that column;
  Tag change ⇒ detected.
- Reuse/extend `ModelReconciler` behavior is already covered.

The dialogs and host wiring are WPF (no unit tests); verified by build + the smoke test.

## Risks / notes
- Partial restore yields an intentionally mixed model (some items old, some current) — surfaced clearly in
  the conflicts dialog and the success message so it is never silent.
- Part B reverses the earlier v2 decision ("restore doesn't touch models"); it now propagates, by request.
- Masterlist restore confirmation (incl. model impact) happens entirely before any write, so Cancel is
  always clean.
- Re-added process items (Part B `Added`) are deliberately not injected into existing models, matching how
  models are built (user selects items).
