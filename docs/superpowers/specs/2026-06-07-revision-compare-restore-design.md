# Revision History — Compare / Restore / View Design

**Date:** 2026-06-07
**Status:** Approved (pending spec review)
**Feature branch:** `feature/revision-history-v2`

## Goal

Add **Compare**, **Restore**, and **View** to the Revision History window so users can
visually diff two revisions side by side, roll the Masterlist back to an earlier snapshot,
and open any single revision read-only — for both the Masterlist and individual models,
with Restore restricted to the Masterlist.

## Background (current state)

- Revision snapshots are full `PfmeaMasterList` JSON files (`rev_NNN.json`) written by
  `RevisionStore` into a per-document `rev_hist/` folder, capped at 100 (FIFO). Masterlist
  and model snapshots share the exact same JSON shape.
- `RevisionHistoryWindow` (`RevisionHistoryViewModel`) is a read-only, date-filterable list
  reused for both the Masterlist (`MainViewModel.OpenMasterlistHistory`) and a single model
  (`ModelsTabViewModel.History`). Compare/Restore are currently inert buttons (`IsEnabled=False`,
  "Coming soon").
- `RevisionProjection` (tested) turns `RevisionInfo[]` into `RevisionRow[]` (newest first,
  date filter, "Current" badge on the highest-numbered revision).
- A saved model/Masterlist is rendered read-only by `ModelViewViewModel` + `ModelViewWindow`
  (Cover tab + one `ModelSheetView` grid per PFMEA sheet, with header colours from the linked xlsx).
- `SelectModelRowsDialog` already implements the **">" cursor column** pattern (a leading
  `DataGridTemplateColumn` whose ">" shows only on the row whose cell was last clicked) and the
  **segmented control** pattern (`Seg.TagFilter` radio buttons inside a `Seg.Track` border;
  selected fill is orange `#E08A1E`).
- The Masterlist save path (`MainViewModel.SaveMasterlist(AuditContext)`) already performs
  *save JSON → record revision → append audit*, and Excel write-through is a separate best-effort step.

## Scope

In scope:
- Compare two revisions side by side (Masterlist and model).
- View a single revision read-only (Masterlist and model).
- Restore an earlier revision (**Masterlist only**).
- Audit + new-revision bookkeeping for Restore.

Out of scope / explicitly excluded:
- **Restore for models** — the Restore segment is disabled/greyed in the model window.
- **Propagating a Masterlist restore into models** — Restore rewrites only the Masterlist
  document. Each model's existing sync indicator surfaces drift; users reconcile per-model as
  today. (Decision confirmed with user; safe + per-model reversible.)
- Field-level/textual diff highlighting. Compare is a side-by-side visual review with
  independent scrolling; the user compares by eye.

## Interaction design (Revision History window)

```
┌─ REVISION HISTORY ─ Masterlist ───────────────────────────────┐
│  [ Compare | Restore ]            From [📅 Any] [×]  To [📅…]   │
├───────────────────────────────────────────────────────────────┤
│  >   ☐   Revision           Date              Status           │
│      ☑   Rev 013 (Current)  2026-06-07 09:12  just now         │
│  >   ☑   Rev 012            2026-06-06 14:01  1d ago           │
│      ☐   Rev 011 (dimmed)   2026-06-05 …      2d ago           │
├───────────────────────────────────────────────────────────────┤
│                          [ View ]  [ Compare ]          [Close]│
└───────────────────────────────────────────────────────────────┘
```

- **Segmented toggle** `[ Compare | Restore ]`, styled like `Seg.TagFilter` (All/General/Special).
  **Compare is selected by default**; exactly one mode is always active (no neutral state).
  In the **model** window, **Restore is disabled/greyed** (Compare-only).
- Two leading columns are always present (a mode is always active):
  - **`>` cursor column** — marks the row whose cell was last clicked (independent of ticks),
    reusing the `SelectModelRowsDialog` pattern.
  - **tick column** — a checkbox per row.
- **Compare mode:** tick **exactly 2**. Once 2 are ticked, every other row is **dimmed and
  un-tickable** (clear one to change). The **Compare** button enables only at exactly 2.
- **Restore mode:** tick **exactly 1**. Once 1 is ticked, the rest are dimmed/un-tickable.
  The **Restore** button enables only at exactly 1.
- **View** button is present in both modes; enabled whenever a `>` cursor row exists; opens that
  single revision read-only in the existing `ModelViewWindow`.
- Bottom action row per mode: Compare → `[ View ]  [ Compare ]`; Restore → `[ View ]  [ Restore ]`;
  both keep `[ Close ]`. Switching mode clears the current tick selection.
- The existing **date filter** (calendar popups + red × clear) is unchanged. Filtering hides rows;
  any hidden row that was ticked is cleared from the selection so the cap logic stays consistent.

### Button colours
- **Compare** — orange `#E08A1E`, white text (new `Btn.Compare` style; matches the segmented
  selected colour).
- **Restore** — primary blue (`Btn.Primary`). Restore reads as "apply", and it is reversible
  (it records a new revision, so a user can restore forward again). Not red — that is reserved
  for destructive Delete.

## Compare window

`CompareRevisionsWindow` + `CompareRevisionsViewModel`.

- Header: `Revision Comparison` + `Rev A   vs   Rev B`.
- One shared `TabControl` with the same four tabs as the model view: **Cover**, **PFMEA (SMT)**,
  **PFMEA (BE)**, **PFMEA (Shipping)**. Selecting a tab shows that one sheet for **both**
  revisions at once.
- Each tab's content is a **2-column grid**: left = revision A, right = revision B. The Cover tab
  hosts two read-only `CoverTabView`s; each sheet tab hosts two `ModelSheetView`s. Each side
  scrolls independently (`ModelSheetView` already provides its own scroll viewers).
- `CompareRevisionsViewModel` holds a left and a right `ModelViewViewModel` (built from the two
  snapshots + the current linked-xlsx header colours). The window's code-behind loads the
  per-sheet items/colours into the six sheet views (3 sheets × 2 sides), mirroring how
  `ModelViewWindow` loads its three.
- `Close` button at the bottom. Modeless-style read-only review (opened via `ShowDialog`,
  owned by the history window).

## View

Reuses `ModelViewViewModel` + `ModelViewWindow` unchanged. Title is set to
`"<Masterlist|ModelName> — Rev NNN"`. Header colours come from the current linked xlsx
(best-effort, same as `OpenMasterlistView` / model `View`).

## Restore flow (Masterlist only)

1. **Guard "already latest":** if the chosen revision's content already equals the live JSON,
   show *"This is already the latest revision."* and stop (no write).
2. **Confirm:** a dialog — *"Restore the Masterlist to Rev NNN? This overwrites the current
   Masterlist data and records a new revision. Models are not changed."* Cancel aborts entirely.
3. **Excel lock guard:** `IsXlsxLockedWarn()` — if the Masterlist xlsx is open, abort with the
   existing warning.
4. **Service restore** (`IHistoryService.RestoreMasterlistRevision`): overwrite the live
   Masterlist JSON with the snapshot, record a **new** revision (so history stays append-only),
   append a **"Restore Revision"** audit entry. No model is touched.
5. **Host post-steps** (`MainViewModel`): reload the Masterlist (`_repo.Load` → `BindMasterList`),
   write-through to Excel (best-effort), refresh the sync pill, show a success status, and **close
   the history window** so the new revision is visible when reopened.

Multi-user safety: the restore writes through the same file paths as every other save; after
restore `BindMasterList` re-baselines the loaded-JSON stamp, so the stale-cache poll is not
falsely triggered by our own write.

## Components

### `Pfmea.Services` (pure, unit-tested)

**`RevisionSelectionState`** — pure mode/selection rules:
- `Mode` (`Compare` | `Restore`); `SetMode(mode)` clears ticks.
- `Toggle(int number)` — adds/removes a tick subject to the cap (2 for Compare, 1 for Restore).
- `IsSelectable(int number)` — `true` if already ticked or the cap is not yet reached
  (drives row dimming).
- `Cursor` (int?) — set independently of ticks; `CanView => Cursor != null`.
- `CanCompare => Mode==Compare && ticked.Count==2`; `CanRestore => Mode==Restore && ticked.Count==1`.
- `SelectedNumbers` — the ticked numbers (ordered for Compare as A,B).

**`IHistoryService` / `HistoryService` additions:**
- `PfmeaMasterList? LoadMasterlistRevision(string customer, int number)`
- `PfmeaMasterList? LoadModelRevision(string customer, string modelName, int number)`
  — read `rev_NNN.json` via `RevisionStore.ReadSnapshot` and deserialize with `RevisionJson.Options`;
  return `null` on missing/malformed.
- `Result<RestoreOutcome> RestoreMasterlistRevision(string customer, int number, string user)`
  — read the snapshot text; if it equals the live JSON text, return `RestoreOutcome(Changed:false, 0)`;
  otherwise write the snapshot text to the live Masterlist JSON path, then
  `RecordMasterlistRevision` (snapshots the now-restored live JSON → new number) and append an
  audit entry `("Restore Revision", "Rev NNN", "Restored Masterlist from revision history", [], newRev)`.
  Return `RestoreOutcome(Changed:true, newRev)`.

**`RestoreOutcome`** — `record RestoreOutcome(bool Changed, int NewRevisionNumber)`.

### `Pfmea.App` (WPF, thin)

**`RevisionHistoryContext`** (plain class) — what a host hands to the history VM:
- `string Title`, `bool CanRestore`, `IReadOnlyDictionary<string,List<string?>>? HeaderColors`
- `Func<int, PfmeaMasterList?> LoadSnapshot`
- `Action<int,int> Compare` (open `CompareRevisionsWindow` for A,B)
- `Action<int> View` (open `ModelViewWindow`)
- `Action<int>? Restore` (null when `CanRestore` is false)

**`RevisionRowItem`** — wraps a `RevisionRow` and adds `IsTicked`, `IsSelectable`, `IsCursor`
observable properties for the grid.

**`RevisionHistoryViewModel`** (reworked) — owns a `RevisionSelectionState`, the
`ObservableCollection<RevisionRowItem>`, `Mode`, `RestoreEnabled`, and commands
`CompareCommand` / `RestoreCommand` / `ViewCommand` that delegate to the context callbacks.
Toggling a tick / moving the cursor updates each row's `IsTicked/IsSelectable/IsCursor` and
re-evaluates command `CanExecute`. A successful restore raises `CloseRequested` so the window closes.

**`CompareRevisionsWindow` + `CompareRevisionsViewModel`** — as described under "Compare window".

**Host wiring:**
- `MainViewModel.OpenMasterlistHistory` → build `RevisionHistoryContext` with `CanRestore=true`,
  `LoadSnapshot = n => _history.LoadMasterlistRevision(customer, n)`, header colours from the linked
  xlsx, `Compare`/`View` opening the respective windows, and `Restore = RestoreMasterlistRevision`.
- `ModelsTabViewModel.History` → build it with `CanRestore=false`, `LoadSnapshot` via
  `LoadModelRevision`, `Compare`/`View` only, `Restore=null`.
- `MainViewModel.RestoreMasterlistRevision(int n)` implements the Restore flow above.

### Theme
- New `Btn.Compare` style in `Controls.xaml` (orange `#E08A1E` fill, white text, hover slightly
  darker), modelled on `Btn.Primary`.
- Restore reuses `Btn.Primary`.

## Files

Create:
- `src/Pfmea.Services/Revisions/RevisionSelectionState.cs`
- `src/Pfmea.Services/Revisions/RestoreOutcome.cs`
- `src/Pfmea.App/ViewModels/RevisionRowItem.cs`
- `src/Pfmea.App/ViewModels/CompareRevisionsViewModel.cs`
- `src/Pfmea.App/Views/CompareRevisionsWindow.xaml` (+ `.xaml.cs`)
- `tests/Pfmea.Tests/RevisionSelectionStateTests.cs`
- (additions to) `tests/Pfmea.Tests/HistoryServiceTests.cs`

Modify:
- `src/Pfmea.Services/Revisions/IHistoryService.cs`, `HistoryService.cs`
  (Load*Revision, RestoreMasterlistRevision; expose `RevisionJson.Options` to the assembly as needed)
- `src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs` (rework)
- `src/Pfmea.App/Views/RevisionHistoryWindow.xaml` (+ `.xaml.cs`) — segmented toggle, `>`/tick
  columns, mode-driven buttons, cursor handling
- `src/Pfmea.App/ViewModels/MainViewModel.cs` (context + restore flow)
- `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs` (context, restore disabled)
- `src/Pfmea.App/Theme/Controls.xaml` (`Btn.Compare`)

## Testing

`RevisionSelectionStateTests`:
- Compare mode: ticking 2 ⇒ `CanCompare`; a 3rd is rejected and non-ticked rows report
  `IsSelectable==false`; un-ticking re-enables.
- Restore mode: ticking 1 ⇒ `CanRestore`; a 2nd is rejected until the first is cleared.
- `SetMode` switch clears ticks and recomputes `CanCompare`/`CanRestore`.
- Cursor is independent of ticks (`CanView` toggles with `Cursor`).

`HistoryServiceTests` additions:
- `LoadMasterlistRevision` / `LoadModelRevision` round-trip: after recording a revision, the
  loaded snapshot equals the saved data; missing/malformed ⇒ `null`.
- `RestoreMasterlistRevision`: restoring an older revision overwrites the live JSON, returns
  `Changed=true` with a new revision number, the new revision count increases by one, and a
  "Restore Revision" audit entry is appended; restoring content identical to live returns
  `Changed=false` and writes nothing.

## Risks / notes
- The Tests project cannot reference WPF; all genuinely-logical pieces (selection rules, restore,
  snapshot loading) live in `Pfmea.Services` and are covered. The view-models/windows are thin glue.
- Restore deliberately ignores models; drift is surfaced (not auto-fixed) by the existing per-model
  sync indicator — consistent with how Masterlist edits already behave.
