# Revision History & Audit Log — Design

**Date:** 2026-06-05
**Status:** Approved (ready for implementation planning)

## Goal

Add lightweight revision history (full JSON snapshots) and a human-readable audit log to both the
Masterlist and Models, including Masterlist→Model propagation. Provide the data foundation and a
read-only Revision History window for both, with Compare/Restore present in the UI but not yet
functional.

## Decisions (locked)

1. **Folder layout:** adapt to the existing `json/` convention (NOT the per-model-folder diagram in
   the original request). Models stay flat in `Model Files/json/`.
2. **UI scope:** build the Revision History window for the Masterlist **and** a per-model History
   button this round.
3. **Architecture (Approach A):** a new `Pfmea.Services/Revisions/` unit (`RevisionStore` +
   `AuditLog` + `IHistoryService`), orchestrated by the existing save funnels. Snapshots are never
   taken at the raw repository level (that would capture load-time auto-imports as spurious
   revisions).
4. **Model audit granularity:** coarse — one entry per save (Create / Update / Rebuild / Delete
   Model). Revisions are always full snapshots, so granular detail remains recoverable via Compare
   later.
5. **Retention:** keep every revision (no cap).
6. **User identity:** `Environment.UserName` (consistent with `EditLockService`).

This rev_hist mechanism is the intentional, audited replacement for the timestamped `.bak` backups
that were previously removed by request.

## On-disk layout

```
{customer}/Masterlist/PFMEA/
  audit_log.json                 NEW — masterlist audit trail (doctype level)
  {masterlist}.xlsx              live deliverable (unchanged)
  json/
    pfmea_masterlist.json        live (unchanged)
    rev_hist/
      rev_001.json               full snapshot
      rev_002.json

{customer}/Models/PFMEA/
  audit_log.json                 NEW — shared across all models (doctype level)
  Model Files/
    {ModelName}.xlsx             live deliverable (unchanged)
    json/
      {ModelName}.json           live (unchanged)
      rev_hist/
        {ModelName}/
          rev_001.json
          rev_002.json
```

**Why audit logs sit at the doctype level (not in `json/`):** `ModelRepository.List` globs
`Model Files/json/*.json` (top-directory only) to enumerate models, so an `audit_log.json` placed
there would be mis-read as a model named "audit_log". Putting both audit logs at the `PFMEA` doctype
level keeps them out of every `*.json` enumeration and matches the original request's diagram. The
`rev_hist/` snapshots stay under `json/` (subfolder → excluded by the top-directory-only globs).

### Revision snapshot (`rev_NNN.json`)

An exact, full copy of the JSON as committed — the same `PfmeaMasterList` shape, including
`metadata.createdAt` / `metadata.lastModifiedAt`. No wrapper object, so:

- **Restore** (future) = copy `rev_NNN.json` back over the live file.
- **Compare** (future) = diff two snapshots directly.
- The revision **date** is read from the snapshot's own `metadata.lastModifiedAt` (fallback: file
  mtime). The **number** comes from the filename.

### Audit log (`audit_log.json`)

A JSON array, camel-cased to match the rest of the app. Example entry:

```json
{
  "timestamp": "2026-06-04T14:25:00+08:00",
  "user": "aaron.lee",
  "action": "Update Process Item",
  "target": "SMT • A10 Placement",
  "details": "Now 5 rows",
  "affectedModels": ["Model_A", "Model_B"],
  "revision": 7
}
```

- `revision` links the entry to the snapshot it produced.
- For the **shared models** log, `target` carries the model name (e.g. `"Model_A"`) and `revision`
  is that model's rev number.
- `affectedModels` is `[]` for non-propagating actions.

## Service units (`Pfmea.Services/Revisions/`)

### Records

```csharp
public sealed record AuditEntry(
    DateTimeOffset Timestamp,
    string User,
    string Action,
    string Target,
    string Details,
    IReadOnlyList<string> AffectedModels,
    int Revision);

public sealed record RevisionInfo(int Number, DateTimeOffset Date, string FilePath);

/// Action + details supplied by a caller that wants an audit entry written alongside a save.
public sealed record AuditContext(string Action, string Target, string Details,
    IReadOnlyList<string>? AffectedModels = null);
```

### `RevisionStore` (pure persistence — folders + JSON strings only)

- `int WriteSnapshot(string revHistFolder, string jsonContent)` — collision-safe sequential
  numbering: `next = (max existing rev_* number) + 1`; create `rev_{n:000}.json` with
  `FileMode.CreateNew`; on `IOException` (another user took that number), re-scan and retry. Returns
  the number used. **This is the multi-user safety guarantee (CLAUDE.md #10)** — concurrent writers
  never clobber a snapshot.
- `IReadOnlyList<RevisionInfo> List(string revHistFolder)` — enumerate `rev_*.json`, parse the
  number, read the date from each snapshot's `metadata.lastModifiedAt` (fallback file mtime). Sorted
  ascending by number. Missing folder → empty list.
- `string ReadSnapshot(string revHistFolder, int number)`.

`rev_{n:000}` keeps the spec's `rev_001` form and grows naturally past 999 (`rev_1000`). The UI
renders "Rev 001".

### `AuditLog`

- `void Append(string auditPath, AuditEntry entry)` — read existing array (empty if absent), append,
  write atomically via the existing `JsonBackupStore.WriteAtomic`. Best-effort under concurrent
  writers (last-writer-wins, same semantics as the live JSON today); a short create-retry guards the
  read-modify-write.
- `IReadOnlyList<AuditEntry> Read(string auditPath)` — empty list when absent/unreadable.

### `IHistoryService` / `HistoryService`

Composes `RevisionStore` + `AuditLog` + `AppPaths`. Snapshots the **already-saved** live JSON so a
revision is byte-for-byte what is on disk.

```csharp
int  RecordMasterlistRevision(string customer);             // snapshot live masterlist -> rev #
void AppendMasterlistAudit(string customer, AuditEntry e);
int  RecordModelRevision(string customer, string modelName);
void AppendModelAudit(string customer, AuditEntry e);

IReadOnlyList<RevisionInfo> ListMasterlistRevisions(string customer);
IReadOnlyList<RevisionInfo> ListModelRevisions(string customer, string modelName);
IReadOnlyList<AuditEntry>   ReadMasterlistAudit(string customer);
IReadOnlyList<AuditEntry>   ReadModelAudit(string customer);
```

### `AppPaths` additions

```csharp
string MasterlistRevHistFolder(string customer);   // .../Masterlist/PFMEA/json/rev_hist
string MasterlistAuditLogPath(string customer);     // .../Masterlist/PFMEA/audit_log.json
string ModelRevHistFolder(string customer, string modelName); // .../Model Files/json/rev_hist/{name}
string ModelsAuditLogPath(string customer);         // .../Models/PFMEA/audit_log.json
```

Registered in `ServiceRegistration` as singletons. `RevisionStore`/`AuditLog` are stateless;
`HistoryService` depends on `PathContext` (for `AppPaths`), `RevisionStore`, and `AuditLog`. It reads
the live JSON file directly (`File.ReadAllText` of `PfmeaJsonPath` / `ModelJsonPath`) and writes that
exact content into `rev_hist`, so a snapshot is byte-for-byte what was just saved.

The save layer stamps every audit entry's `Timestamp` (now), `User` (`Environment.UserName`), and
`Revision` (the rev # just produced). Callers therefore only ever supply an `AuditContext`
(Action / Target / Details / AffectedModels); they never construct a full `AuditEntry` themselves.

## Wiring (triggers → revision + audit)

### Masterlist (`MainViewModel`)

Add a `SaveMasterlist(AuditContext audit)` overload. On a successful `_repo.Save`, it calls
`RecordMasterlistRevision`, builds the full `AuditEntry` (stamping timestamp/user/rev), then
`AppendMasterlistAudit`. The existing parameterless `SaveMasterlist()` (used by load-time
cover-import paths) stays snapshot-free.

| Handler | Action | Target | Details | affectedModels |
|---|---|---|---|---|
| `PersistCoverChanges` | Update Cover Page | "Cover" | "Cover updated" | — |
| `PersistProcessItemRows` | Update Process Item | "{sheet} • {code} {name}" | "Now N rows" | affected list |
| `CreateProcessItem` | Create Process Item | "{sheet} • {code} {name}" | "Added with N rows" | — |
| `DeleteProcessItemFromSheet` | Delete Process Item | "{sheet} • {code} {name}" | "Removed (and from N models)" | affected list |
| `MoveProcessItem` | Reorder Process Items | "{sheet} • {code}" | "Moved up/down" | — |

The handlers supply only an `AuditContext`; `SaveMasterlist` stamps timestamp/user/rev. The spec's
row-level actions (Add/Delete/Edit Row, Change Tag, Reorder Rows) all commit through the one
"Apply Changes" path, so they collapse into a single **Update Process Item** entry per apply.
`affectedModels` is computed before mutation (handlers already do this); the rev number is known
after save; the audit entry is written last.

### Models (`ModelService.SaveModel` as the single funnel)

```csharp
// Return type is unchanged (Result). SaveModel writes the audit entry itself, so the rev
// number never has to leave the method, and no caller's return handling changes.
Result SaveModel(string customer, string modelName, string masterlistXlsxPath,
    PfmeaMasterList model, AuditContext? audit = null);
```

On success: record a model revision; if `audit` is non-null, also append a models-audit entry (built
from `audit` + the rev # just produced + `Environment.UserName`).

| Path | audit |
|---|---|
| `ModelCreationViewModel.SaveAsModel` (new model) | Create Model |
| `ModelCreationViewModel.SaveAsModel` (existing model) | Update Model |
| `ImportFromXlsx` (rebuild) | Rebuild Model |
| `PropagateProcessItem` / `RemoveProcessItemFromModels` | `null` → revision only, no audit entry |
| `DeleteModel` | Delete Model audit (no revision — nothing to snapshot) |

Only an optional `AuditContext?` parameter is added to `SaveModel` (interface + impl); the return type
stays `Result`, so existing callers compile unchanged. To avoid touching the ~9 `new ModelService(...)`
call sites in the test suite, `ModelService`'s new `IHistoryService` dependency is an **optional
nullable** constructor parameter (`IHistoryService? history = null`); DI always supplies the real one,
and `SaveModel` no-ops history when it is null (legacy test behaviour preserved).

### Propagation example

Masterlist row-edit on a process item used by Model_A and Model_B:

1. `SaveMasterlist(Update Process Item, affected=[A,B])` → masterlist Rev N + 1 masterlist audit
   entry (affectedModels `[A,B]`).
2. `PropagateProcessItem` → `SaveModel(A, audit:null)` → Model_A revision;
   `SaveModel(B, audit:null)` → Model_B revision.

Result: **1 masterlist rev + 1 masterlist audit + Model_A rev + Model_B rev** — matching the
required output. No per-model audit entries for propagation (captured in the masterlist entry).

### Delete

`DeleteModel` writes a "Delete Model" audit entry but no new revision (there is no post-delete state
to snapshot). The model's existing `rev_hist/{ModelName}/` folder and the shared audit entry are
**left in place** as the historical trail, consistent with "preserve every version" and future
Restore.

## UI: Revision History window

### Entry points

- **Masterlist:** a "Revision History" button (clock icon) beside the Sync Status pill in
  `MainWindow.xaml` (new grid column), bound to `OpenMasterlistHistoryCommand` on `MainViewModel`.
- **Models:** a per-model "History" button in the Models table (beside View / Edit), bound to a
  command on `ModelsTabViewModel`; opens the same window scoped to the selected model.

### `RevisionHistoryWindow` + `RevisionHistoryViewModel` (reused for both scopes)

- Title reflects scope: "Masterlist — Revision History" / "{ModelName} — Revision History".
- Top bar: **[ Compare ]** **[ Restore ]** buttons — present but **disabled** this round (tooltip
  "Coming soon"). No backend.
- Filters: **Date From** / **Date To** date pickers; filter the list to the inclusive range.
- Table columns:
  - **Revision** — "Rev 001"
  - **Date** — `yyyy-MM-dd HH:mm`
  - **Status** — relative time via a new `RelativeTimeConverter` ("10m ago", "4h ago", "2d ago",
    "1mo 3d ago").
- Read-only; sourced from `IHistoryService.ListMasterlistRevisions` /
  `ListModelRevisions(customer, modelName)`.

`audit_log.json` is written on every tracked action to support the future "Export audit logs" goal;
a dedicated audit-log viewer is out of scope this round. (An optional 4th "Action" column, joined
from the audit entry by revision number, can be added cheaply if wanted later.)

## Testing (xUnit + FluentAssertions, matching the existing suite)

- **RevisionStoreTests** — sequential `rev_001` numbering; collision retry (pre-create `rev_001` →
  next is `rev_002`); `List` parses number + date from snapshot metadata; `ReadSnapshot` round-trips.
- **AuditLogTests** — append-to-empty creates an array; appends accumulate in order; camelCase
  serialization; `Read` of a missing file returns empty.
- **HistoryServiceTests** — masterlist snapshot is byte-equivalent to the live JSON; rev numbers
  increment; model revisions land under `rev_hist/{modelName}/`; audit paths resolve correctly.
- **ModelService tests** — `SaveModel` creates Rev 1 on first save; `PropagateProcessItem` creates a
  revision for each affected model and no models-audit entries; `ImportFromXlsx` writes a
  "Rebuild Model" audit; `DeleteModel` writes a "Delete Model" audit with no new revision.
- `MainViewModel` handlers stay thin (logic lives in `HistoryService`), so coverage sits at the
  service level, consistent with the current tests.

## Out of scope (this round)

- Functional Compare and Restore (UI controls present but disabled).
- Audit-log viewer / export.
- Granular model audit entries (diff-based).
- Revision retention/pruning.
- Backfilling history for masterlists/models that already exist — the first tracked change after
  this ships becomes their Rev 001.
```

