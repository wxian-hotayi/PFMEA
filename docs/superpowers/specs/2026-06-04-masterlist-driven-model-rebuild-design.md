# Masterlist-Driven Model Rebuild — Design

**Date:** 2026-06-04
**Status:** Approved (pending spec review)
**Area:** `Pfmea.Services/Models`, `Pfmea.App` (Models tab + sync dialog)

## 1. Problem & Philosophy

Today, importing or reconciling a model Excel treats the Excel's **row contents** as
meaningful data: `ModelValidator` blocks the import when the Excel has rows the
Masterlist doesn't define, and `ImportFromXlsx` saves the Excel's contents verbatim as
the model JSON. This makes a hand-edited or hand-built Excel a partial source of truth.

**New philosophy:** the **Masterlist is the only source of truth**. A model Excel is read
*only* to discover **which process items (by `Code`, per sheet) the model is about**.
Everything else — row items, row order, row additions/removals, descriptions, and the
cover page — is rebuilt from the Masterlist and the cover template. Whatever was manually
entered in the Excel is ignored.

### Scope decisions (confirmed)

1. **Everywhere** — the Excel is never imported as content. This applies to orphan import,
   MissingData rebuild, and the per-model drift reconcile.
2. **Existing models** — handled like the Masterlist's own drift flow (the shared sync
   dialog), **but** the "Use Excel" option is dropped for models: a drifted model's Excel is
   restored from its trusted JSON; edited Excel values are never pulled in. The model JSON
   stays that model's source of truth (so the user's enabled Special rows and cover values
   survive). Full Masterlist rebuild is used only when **no trusted JSON exists** (orphan /
   deleted JSON).
3. **Regenerate the .xlsx** on rebuild (overwriting the user's manual file). Consistent with
   the project's established no-backups direction (`JsonBackupStore` keeps none "by request"),
   the discarded Excel is **not** backed up. JSON and Excel must agree after a rebuild.
4. The green **"Rebuild JSON/Excel"** confirm dialog applies only to the MissingData
   rebuild prompt.

## 2. Validation Rules

A model is **rebuildable** iff, for every process item found in its Excel, that item's
`Code` exists in the corresponding Masterlist sheet (`SMT` / `BE` / `Shipping`).

- **Pass:** all Excel process-item Codes exist in the Masterlist → the model can be rebuilt.
- **Fail:** any Code is missing → rebuild is **blocked**; the user is told which Process
  Item / Code could not be found in the Masterlist.

Row contents, row counts, descriptions, and the cover page are **never** validated.

## 3. Components

### 3.1 `ModelValidator` (rewrite) — Service

`IReadOnlyList<string> Validate(PfmeaMasterList modelFromXlsx, PfmeaMasterList masterlist)`
keeps its signature; the semantics change to **Code-existence only**:

- For each sheet, build a set of Masterlist Codes (case-insensitive).
- For each Excel process item, if its `Code` is not in that set, add:
  > `Process Item "{code} - {name}" was found in the Excel but does not exist in the
  > Masterlist, so the model cannot be rebuilt.`
- Empty list ⇒ rebuildable.

Deleted: `ValidateRows`, `StructuralKey`, `RowLabel` (row-content logic). `Describe`/`Norm`
kept as needed for messages.

### 3.2 `ModelRebuilder` (new) — Service

A pure, static builder parallel to `ModelReconciler`, but a **full overwrite**:

```
PfmeaMasterList Rebuild(PfmeaMasterList referenceModel, PfmeaMasterList masterlist, string customer)
```

`referenceModel` is the model read from its Excel; only its process-item `Code`s (per sheet) are
used as the rebuild target set — its rows/cover are ignored.

- For each sheet and each target `Code` present in the Masterlist sheet: clone the
  Masterlist `ProcessItem`, then set `Rows` to the Masterlist item's **General rows only**
  (`Tag` empty or `"General"`, case-insensitive). **Special rows are excluded.**
- **Cover:** clone the Masterlist cover's field **titles** with `Value` reset to the template
  default (blank). If the Masterlist has no cover, the rebuilt cover is empty.
- Process-item order follows the Masterlist's order for the targeted codes.
- Sets `Customer`. Metadata timestamps are set by the caller / `SaveModel`.

"General = selected/mandatory, Special = unticked/optional" is represented exactly as the
rest of the app already does it: a row is *selected* by being **present** in the model.
Special rows are later enabled by the user through the existing `SelectModelRowsDialog`.

`ModelReconciler` is **unchanged** — it remains the least-destructive merge used by
`PropagateProcessItem` for incremental Masterlist edits to existing models.

### 3.3 `ModelService` (Service)

- **`ImportFromXlsx(customer, xlsxPath)`** → rebuild flow:
  1. Read the Excel; extract the `(sheet, Code)` set (contents otherwise ignored).
  2. Require a Masterlist; if none, fail.
  3. `Validate` the Codes; if any missing, fail with the validation message (rebuild blocked).
  4. `ModelRebuilder.Rebuild(...)` to build the fresh model.
  5. Resolve the Masterlist xlsx **template path** (the customer's linked Masterlist
     workbook, via `Metadata.LinkedXlsxRelativePath` + `AppPaths.ResolveXlsx`); if it cannot be
     found, fail (the template is required to regenerate the deliverable).
  6. **`SaveModel(customer, name, masterlistXlsxPath, model)`** (writes JSON + regenerates the
     `.xlsx` from the Masterlist template, overwriting the manual file — no backup). Seed
     metadata dates from the original file where sensible.
- **`ApplyModelSync(customer, modelName, direction)`** → remove the `UseExcel` branch for
  models. `UseJson` rewrites the Excel from the saved JSON; `Skip` no-ops. (If a `UseExcel`
  value reaches it for a model, treat it as unsupported / no-op.)
- **`CheckModelSync`** → `Validate` now reports Code-existence problems (state `Invalid` ⇒
  "a Code in the Excel is not in the Masterlist"). Drift (Excel ≠ JSON) is still detected so
  the UI can offer to restore the Excel, but resolution is Use-JSON-only.
- **`SyncOrphans`** → **never auto-creates a JSON.** A valid PFMEA workbook with no JSON is
  reported as **`Importable`** (a new `SyncState`) so the user is told it can be built but nothing
  is created silently; a non-PFMEA file is `NotImportable`; a known model whose JSON went missing
  is `MissingData`. Code validation against the Masterlist happens only when the user explicitly
  triggers the build (via `ImportFromXlsx`), not during this scan. `OrphanReconcileResult` gains an
  `Importable` list.

#### No Excel backup

The project removed its timestamped-backup mechanism "by request" (`JsonBackupStore` keeps no
`.bak` copies; the live file is the source of truth). To stay consistent, the rebuild does
**not** back up the manual `.xlsx` it overwrites — it is regenerated from the Masterlist
template like any other model deliverable.

### 3.4 UI (App)

- **`ConfirmDialog` (new, themed WPF window):** message + a **green primary button (white
  text)** + a Cancel button; returns a bool. Uses the existing `Theme/Controls.xaml`
  styles (new `PrimaryActionButton` green style if none exists). Replaces the
  `MessageBox.Show(..., OKCancel, ...)` MissingData prompt in
  `ModelsTabViewModel.CheckSync`. Primary button label: **"Rebuild JSON/Excel"**.
- **`SyncReportDialogViewModel` / `SyncReportDialog.xaml`:** add an `AllowUseExcel` flag
  (`true` = Masterlist, unchanged; `false` = models). When `false`, the "Use Excel" radio is
  hidden and the default selection is `UseJson`. The model drift path passes `false`.
- **`ModelsTabViewModel.CheckSync`:**
  - `Importable` (manual Excel, no JSON yet) → `ConfirmDialog` ("Rebuild JSON/Excel", green) →
    `ImportFromXlsx` (build from Masterlist). Nothing is created until the user confirms.
  - `MissingData` (JSON deleted) → `ConfirmDialog` ("Rebuild JSON/Excel", green) → `ImportFromXlsx`.
  - `Invalid` (Code not in Masterlist) → informative message naming the missing Process
    Item / Code; no Excel-import path is offered.
  - `Drifted` → model reconcile dialog with `AllowUseExcel = false` (restore Excel from JSON).
- The Models list shows an **"Importable"** status pill (amber, actionable) for these orphans; the
  pill text/colour come from the `SyncState*` converters, extended with an `Importable` case.

## 4. Data Flow (rebuild)

```
manual Model_A.xlsx
   │  read (codes only)
   ▼
{(sheet, Code)…}  ──Validate──►  all Codes in Masterlist?
   │ yes                              │ no
   ▼                                  ▼
ModelRebuilder.Rebuild        block: "Process Item/Code not in Masterlist"
   │  (Masterlist rows: General in / Special out; cover template)
   ▼
fresh PfmeaMasterList ──► backup old xlsx ──► SaveModel (JSON + regenerate xlsx)
```

## 5. Error Handling & Edge Cases

- **No Masterlist for the customer:** rebuild fails with a clear message (cannot rebuild
  without the source of truth).
- **Partial Code match:** if *any* Excel Code is missing from the Masterlist, the **whole**
  rebuild is blocked (all-or-nothing), so a half-built model is never produced.
- **Empty model / no process items in Excel:** treated as not rebuildable (nothing to map).
- **Locked xlsx (open in Excel):** existing lock check still applies; the rebuild reports the
  file is open and aborts before overwriting.
- **Masterlist has no cover:** rebuilt model cover is empty (the user adds/fills later).
- **Special-only process item** (a Masterlist item whose rows are all Special): the item is
  still created (it was targeted by Code); it simply has no rows selected until the user
  enables some.

## 6. Testing

- **`ModelValidatorTests`** — rewrite: passes when all Codes exist; fails (named) when a Code
  is missing; never fails on row-content differences (extra/changed/removed rows, reordering).
- **`ModelRebuilderTests`** (new) — General rows included; Special rows excluded; cover taken
  from Masterlist titles with blank values; only targeted Codes appear; Excel row contents /
  order / extra rows are ignored; output independent of Excel cover.
- **`ModelStorageTests` / `ModelReconcileTests`** — audit and update for the new
  `ImportFromXlsx` (rebuild + xlsx regen) and `ApplyModelSync` (no UseExcel) behavior.
- **`ModelReconcilerTests`** — unchanged.

## 7. Out of Scope

- The Masterlist's own sync behavior (it keeps `Use Excel`).
- `PropagateProcessItem` / `RemoveProcessItemFromModels` semantics (incremental edits via
  `ModelReconciler`).
- Domain schema changes — none required; `Tag` drives General/Special and the cover comes
  from the Masterlist.
