# Revision History v2 — Folder Restructure, Cap & UI — Design

**Date:** 2026-06-05
**Status:** Approved (ready for implementation planning)
**Builds on:** `2026-06-05-revision-history-audit-log-design.md` (the v1 feature now merged into `feature/masterlist-driven-model-rebuild`).

## Goal

Restructure the on-disk layout (per-model folders for Models; flatten the Masterlist's `json/` layer), cap revision history at 100 (FIFO) for both Masterlist and models, add a read-only Masterlist View, and refine the revision-history UI (bottom action bar, icon-only black-border History button, calendar-popup date filter).

## Decisions (locked)

1. **Cap:** both Masterlist and each model keep the **newest 100** revisions (FIFO — prune oldest on each new snapshot). Rev numbers keep climbing; the kept set is the latest 100.
2. **Import detection:** under `Model List/`, a **loose `{Name}.xlsx`** OR a **`{Name}/` folder containing an xlsx but no `{Name}.json`** is flagged **Importable**.
3. **Masterlist layout C** (UI): no top Revision-History button; a new bottom action bar holds **View** (existing style) + **History** (icon-only, black border). In-sync pill stays top.
4. **Masterlist View:** reuse the existing `ModelViewWindow` / `ModelViewViewModel` (a masterlist is a `PfmeaMasterList`, same shape as a model), retitled "Masterlist (read-only)".
5. **Date filter:** compact date buttons opening a `Calendar` popup; no keyboard entry; `×` clears a bound to "Any".
6. **Migration:** automatic, best-effort, idempotent — extend the repos' existing `MigrateLayoutIfNeeded`.

## On-disk layout (new)

```
{customer}/Masterlist/PFMEA/
  {masterlist}.xlsx
  pfmea_masterlist.json      ← moved OUT of json/
  audit_log.json             (unchanged location — doctype level)
  rev_hist/                  ← moved OUT of json/ · capped 100 FIFO
    rev_001.json …

{customer}/Models/PFMEA/
  audit_log.json             (unchanged — shared, doctype level)
  Model List/                ← renamed from "Model Files"
    {ModelName}/
      {ModelName}.xlsx
      {ModelName}.json
      {ModelName}.editlock   (per-model cross-user lock; moved inside the folder)
      rev_hist/              ← capped 100 FIFO
        rev_001.json …
```

The `json/` subfolder layer is removed for both Masterlist and Models. Each model is self-contained in its own folder. Audit logs stay at the `PFMEA` doctype level (so they're never enumerated as models/masterlists).

## `AppPaths` changes

Masterlist:
- `PfmeaJsonPath(customer)` → `Path.Combine(PfmeaFolder(customer), PfmeaJsonFileName)` (no `json/`).
- `MasterlistRevHistFolder(customer)` → `Path.Combine(PfmeaFolder(customer), RevHistFolderName)`.
- `MasterlistAuditLogPath` unchanged (`PfmeaFolder/audit_log.json`).
- `PfmeaJsonFolder` is retired for new paths but kept (returning `PfmeaFolder`) only if still referenced by migration cleanup.

Models:
- Rename constant `ModelFilesFolderName` value `"Model Files"` → `"Model List"` (keep the C# name or rename to `ModelListFolderName`; the plan picks one and updates all refs).
- New: `ModelFolder(customer, modelName)` = `Path.Combine(ModelListFolder(customer), modelName)`.
- `ModelXlsxPath(customer, name)` → `ModelFolder/{name}.xlsx`.
- `ModelJsonPath(customer, name)` → `ModelFolder/{name}.json`.
- `ModelRevHistFolder(customer, name)` → `ModelFolder/rev_hist`.
- `ModelEditLockPath(customer, name)` → `ModelFolder/{name}.editlock`.
- `ModelsAuditLogPath` unchanged (`ModelsPfmeaFolder/audit_log.json`).
- `ModelJsonFolder` is retired (per-model layout has no shared json folder); remove or repurpose after callers are updated.

## Migration (auto, best-effort, idempotent)

**Masterlist** (`JsonPfmeaRepository.MigrateLayoutIfNeeded`):
- If `json/pfmea_masterlist.json` exists and `pfmea_masterlist.json` (new) does not, move it up.
- If `json/rev_hist/` exists, move it to `rev_hist/`.
- Remove the now-empty `json/` folder. Existing legacy `backup/` cleanup stays.

**Models** (`ModelRepository.MigrateLayoutIfNeeded`):
- For the old layout (`Model Files/{name}.xlsx` + `Model Files/json/{name}.json` + `Model Files/json/rev_hist/{name}/`): create `Model List/{name}/`, move the xlsx, the json, and the per-model `rev_hist/{name}/` → `Model List/{name}/rev_hist/`.
- Rename/relocate the `Model Files` directory contents into `Model List`. Best-effort, skip-if-target-exists, safe to re-run.

Migration runs on the same access points that call `MigrateLayoutIfNeeded` today (Exists/Load/List). Any file that can't be moved (locked) is left for the next pass.

## `ModelRepository` changes

- `List(customer)`: enumerate `Model List/*/` subdirectories; a subfolder is a model when it contains `{name}.json` (name = folder name). Build `ModelSummary` from that json (as today). The shared `audit_log.json` sits above `Model List/`, so it is never seen.
- `Save(customer, name, model)`: write `ModelFolder/{name}.json` (create the folder).
- `Exists`/`Load`/`Delete`: use `ModelFolder` paths. `Delete` removes the model's JSON; the model folder may be left if it still holds an xlsx (the xlsx delete is handled by `ModelService.DeleteModel`). After both JSON and xlsx are gone, the folder can be removed if empty (best-effort).
- `ListUnlinkedXlsx(customer)`: returns both **(a)** loose `*.xlsx` directly under `Model List/` (name = file name) and **(b)** `Model List/{name}/{name}.xlsx` where `{name}.json` is absent (name = folder name). Excludes Excel temp files (`~$`).

## `ModelService` changes (orphan + import)

- `FindUnlinkedXlsx` wraps `ListUnlinkedXlsx` results into `OrphanXlsxInfo` with the `IsPfmeaWorkbook` check (unchanged contract).
- `SyncOrphans` classification (Importable / MissingData / NotImportable) is unchanged in spirit; it now operates over the new candidate set.
- `ImportFromXlsx(customer, xlsxPath)`: derive name from the xlsx file name; build from the Masterlist; `SaveModel` writes to `Model List/{name}/`. **Final-state guarantee:** after a successful rebuild the only xlsx for the model is `Model List/{name}/{name}.xlsx`; if the source was a loose `Model List/{name}.xlsx` (outside the folder), it is removed once the folder copy is written, so the orphan does not re-appear.
- `DeleteModel`: deletes JSON (audit "Delete Model", no revision — unchanged) + the model xlsx; removes the model folder if empty afterward (rev_hist is retained as history, so a folder with only rev_hist is left in place).

## Revision cap (100, FIFO) — `RevisionStore`

- Add `public const int MaxRevisions = 100;`.
- After a successful `WriteSnapshot`, prune: list `rev_*.json` ascending by number; while count > `MaxRevisions`, delete the lowest-numbered file(s). Best-effort (ignore locked files). `WriteSnapshot` still returns the new number.
- Numbering is never reset; `List`/`ReadSnapshot` are unchanged. Applies uniformly to masterlist and model rev_hist folders (both go through `RevisionStore`).

## UI

### Masterlist read-only View
- **Direct reuse, no new VM/window.** `ModelViewViewModel`'s ctor is already `(string modelName, PfmeaMasterList model, IReadOnlyDictionary<string, List<string?>>? headerColors)` — masterlist-agnostic. `MainViewModel.OpenMasterlistView` builds `new ModelViewViewModel("Masterlist (read-only)", _currentMasterList, headerColorsDict)` and opens `ModelViewWindow` (Owner = MainWindow), mirroring `ModelsTabViewModel.View()`.
- `headerColorsDict` comes from `_reader.ReadHeaderColors(masterlistXlsxPath)` (the same reader call `LoadHeaderColors` already uses), which returns the `Dictionary<string, List<string?>>` the ctor expects.
- `MainViewModel.OpenMasterlistViewCommand` — enabled when `IsPfmeaActive` and a masterlist is loaded; re-evaluated in `RefreshActiveDocument` alongside the other commands.

### Masterlist bottom action bar (`MainWindow.xaml`)
- Add a footer row to the masterlist editor area (inside the tabs Border's grid, or a new row below it, above the status bar), shown only for the PFMEA/masterlist view (`ShowPfmea`).
- Right-aligned: `[ View ]` (`Btn.Ghost`, `OpenMasterlistViewCommand`) then `[ 🕘 ]` (`Btn.IconOutline`, `OpenMasterlistHistoryCommand`).
- **Remove** the Tier-2 top Revision-History button (and its extra column). The In-sync pill stays at Tier 2.

### Models History restyle (`ModelsTabView.xaml`)
- The existing History button becomes `Btn.IconOutline` (icon-only, black border), placed beside View in the right group → `View · 🕘 · Edit`. View/Edit unchanged.

### Shared icon-button style (`Theme/Controls.xaml`)
- New `Btn.IconOutline`: transparent background, `1.5px` solid `Ink` (black) border, rounded corners, padding sized for one glyph, subtle hover (`Panel2` fill). Content is a `TextBlock` using `FontFamily="Segoe MDL2 Assets"`, glyph `` (U+E81C, History). Each button sets `ToolTip="Revision History"`.

### Date filter (`RevisionHistoryWindow.xaml`)
- Replace the two `DatePicker`s with two date buttons (`From` / `To`) whose content shows the picked date (`yyyy-MM-dd`) or "Any". Each button toggles a `Popup` containing a WPF `Calendar`; `Calendar.SelectedDatesChanged` sets the VM's `DateFrom`/`DateTo` and closes the popup. A small `×` button next to each clears that bound to null ("Any").
- The VM (`RevisionHistoryViewModel`) keeps `DateFrom`/`DateTo` (`DateTime?`) and the existing `RevisionProjection`-backed filter — only the input controls change. Minimal code-behind drives the popup open/close + calendar→VM wiring.

## Testing

Service-layer (xUnit, where the logic lives):
- **Path helpers** — new masterlist (no `json/`) and per-model (`Model List/{name}/…`) paths; audit logs still at doctype level.
- **Migration** — old masterlist `json/` layout → flat (json + rev_hist moved, `json/` gone); old flat model layout → `Model List/{name}/` (xlsx + json + rev_hist moved); idempotent (second run is a no-op); models migration does not pick up the shared `audit_log.json`.
- **`ModelRepository.List`** — enumerates per-model folders; ignores a folder with no json; ignores loose xlsx.
- **`ListUnlinkedXlsx` / orphan** — loose xlsx and folder-with-xlsx-no-json both surface; folder with xlsx+json does not; `~$` temp ignored.
- **`ImportFromXlsx`** — builds into `Model List/{name}/`; a loose source xlsx is gone afterward (no duplicate orphan).
- **`RevisionStore` FIFO** — writing the 101st snapshot prunes the oldest so exactly 100 remain; the newest is kept; numbering keeps climbing.
- Existing v1 history tests continue to pass against the new paths.

UI (build + manual E2E): masterlist View opens read-only and matches the models View behavior; bottom bar shows View + icon History; top button removed; models History is the icon-only black-border button; the date filter uses calendar popups with no typing and an "Any/clear" affordance.

## Out of scope (unchanged from v1)

- Functional Compare/Restore (still present-but-disabled).
- Audit-log viewer/export; granular model audit; local-vs-UTC timestamp display (still UTC).
