# Revision History & Audit Log Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add full-snapshot revision history + a human-readable audit log to the Masterlist and Models (including Masterlist→Model propagation), with a read-only Revision History window for both.

**Architecture:** A new `Pfmea.Services/Revisions/` unit (`RevisionStore`, `AuditLog`, `IHistoryService`) is orchestrated by the existing save funnels — `MainViewModel` for the Masterlist and `ModelService.SaveModel` for models. Snapshots are full copies of the just-saved JSON; audit logs are append-only JSON arrays at the PFMEA doctype level. The UI reuses one `RevisionHistoryWindow` for both scopes.

**Tech Stack:** C#/.NET 8, WPF, CommunityToolkit.Mvvm, System.Text.Json, ClosedXML, xUnit + FluentAssertions.

**Reference spec:** `docs/superpowers/specs/2026-06-05-revision-history-audit-log-design.md`

**Conventions for every task:**
- Build: `dotnet build` (run from repo root). Expected: `Build succeeded` with 0 errors.
- Test a class: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~<ClassName>"`.
- Commit at the end of each task (the repo's `main` already carries unrelated WIP — only `git add` the exact files each step names; never `git add -A`).

---

### Task 1: AppPaths history-path helpers

**Files:**
- Modify: `src/Pfmea.Services/Common/AppPaths.cs`
- Test: `tests/Pfmea.Tests/AppPathsHistoryTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/AppPathsHistoryTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Services.Common;
using Xunit;

namespace Pfmea.Tests;

public class AppPathsHistoryTests
{
    private readonly AppPaths _p = new(Path.Combine("C:", "root"));

    [Fact]
    public void MasterlistRevHistFolder_IsUnderJsonFolder()
    {
        _p.MasterlistRevHistFolder("Cust").Should().EndWith(
            Path.Combine("Cust", "Masterlist", "PFMEA", "json", "rev_hist"));
    }

    [Fact]
    public void MasterlistAuditLogPath_IsAtDocTypeLevel()
    {
        _p.MasterlistAuditLogPath("Cust").Should().EndWith(
            Path.Combine("Cust", "Masterlist", "PFMEA", "audit_log.json"));
    }

    [Fact]
    public void ModelRevHistFolder_IsPerModelUnderJson()
    {
        _p.ModelRevHistFolder("Cust", "Model_A").Should().EndWith(
            Path.Combine("Cust", "Models", "PFMEA", "Model Files", "json", "rev_hist", "Model_A"));
    }

    [Fact]
    public void ModelsAuditLogPath_IsAtDocTypeLevel()
    {
        _p.ModelsAuditLogPath("Cust").Should().EndWith(
            Path.Combine("Cust", "Models", "PFMEA", "audit_log.json"));
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~AppPathsHistoryTests"`
Expected: FAIL to compile — `AppPaths` has no `MasterlistRevHistFolder` etc.

- [ ] **Step 3: Add the helpers**

In `src/Pfmea.Services/Common/AppPaths.cs`, add the constants near the other `const string` declarations and the four methods near `PfmeaJsonFolder` / `ModelJsonFolder`:

```csharp
/// <summary>Subfolder holding per-document revision snapshots.</summary>
public const string RevHistFolderName = "rev_hist";
/// <summary>Human-readable audit-log file name (kept at the PFMEA doctype level).</summary>
public const string AuditLogFileName = "audit_log.json";

/// <summary>Masterlist revision snapshots ({customer}/Masterlist/PFMEA/json/rev_hist).</summary>
public string MasterlistRevHistFolder(string customer) =>
    Path.Combine(PfmeaJsonFolder(customer), RevHistFolderName);

/// <summary>Masterlist audit log ({customer}/Masterlist/PFMEA/audit_log.json).</summary>
public string MasterlistAuditLogPath(string customer) =>
    Path.Combine(PfmeaFolder(customer), AuditLogFileName);

/// <summary>A model's revision snapshots ({customer}/Models/PFMEA/Model Files/json/rev_hist/{name}).</summary>
public string ModelRevHistFolder(string customer, string modelName) =>
    Path.Combine(ModelJsonFolder(customer), RevHistFolderName, modelName);

/// <summary>Shared models audit log ({customer}/Models/PFMEA/audit_log.json). Lives at the doctype
/// level so it is never picked up by the Model Files/json/*.json model enumeration.</summary>
public string ModelsAuditLogPath(string customer) =>
    Path.Combine(ModelsPfmeaFolder(customer), AuditLogFileName);
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~AppPathsHistoryTests"`
Expected: PASS (4 tests).

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.Services/Common/AppPaths.cs tests/Pfmea.Tests/AppPathsHistoryTests.cs
git commit -m "feat(history): add AppPaths rev_hist + audit_log path helpers"
```

---

### Task 2: RevisionStore + RevisionInfo + shared JSON options

**Files:**
- Create: `src/Pfmea.Services/Revisions/RevisionJson.cs`
- Create: `src/Pfmea.Services/Revisions/RevisionInfo.cs`
- Create: `src/Pfmea.Services/Revisions/RevisionStore.cs`
- Test: `tests/Pfmea.Tests/RevisionStoreTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/RevisionStoreTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly RevisionStore _store = new();

    public RevisionStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "RevStore_" + Guid.NewGuid().ToString("N"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void WriteSnapshot_NumbersSequentiallyFromOne()
    {
        _store.WriteSnapshot(_dir, "{\"a\":1}").Should().Be(1);
        _store.WriteSnapshot(_dir, "{\"a\":2}").Should().Be(2);
        _store.WriteSnapshot(_dir, "{\"a\":3}").Should().Be(3);

        File.Exists(Path.Combine(_dir, "rev_001.json")).Should().BeTrue();
        File.Exists(Path.Combine(_dir, "rev_003.json")).Should().BeTrue();
    }

    [Fact]
    public void WriteSnapshot_SkipsAnExistingNumber()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "rev_001.json"), "{}"); // pre-existing (e.g. another user)

        _store.WriteSnapshot(_dir, "{\"a\":2}").Should().Be(2);
    }

    [Fact]
    public void ReadSnapshot_RoundTripsContent()
    {
        var n = _store.WriteSnapshot(_dir, "{\"hello\":\"world\"}");
        _store.ReadSnapshot(_dir, n).Should().Be("{\"hello\":\"world\"}");
    }

    [Fact]
    public void List_ReadsNumberAndDateFromSnapshotMetadata()
    {
        var json = "{\"metadata\":{\"lastModifiedAt\":\"2026-01-02T03:04:05+00:00\"}}";
        _store.WriteSnapshot(_dir, json);

        var infos = _store.List(_dir);

        infos.Should().ContainSingle();
        infos[0].Number.Should().Be(1);
        infos[0].Date.Should().Be(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
    }

    [Fact]
    public void List_MissingFolder_ReturnsEmpty()
    {
        _store.List(_dir).Should().BeEmpty();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RevisionStoreTests"`
Expected: FAIL to compile — `Pfmea.Services.Revisions` does not exist.

- [ ] **Step 3: Create the shared JSON options**

Create `src/Pfmea.Services/Revisions/RevisionJson.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pfmea.Services.Revisions;

/// <summary>Serializer options for revision/audit files — identical conventions to the repositories
/// (camelCase, indented, enums as camelCase strings) so files read consistently across the app.</summary>
internal static class RevisionJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
```

- [ ] **Step 4: Create the RevisionInfo record**

Create `src/Pfmea.Services/Revisions/RevisionInfo.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>One listed revision: its sequence number, its date (from the snapshot's metadata), and
/// the snapshot file path.</summary>
public sealed record RevisionInfo(int Number, DateTimeOffset Date, string FilePath);
```

- [ ] **Step 5: Create the RevisionStore**

Create `src/Pfmea.Services/Revisions/RevisionStore.cs`:

```csharp
using System.Text.Json;
using Pfmea.Domain.Models;

namespace Pfmea.Services.Revisions;

/// <summary>
/// Persists immutable, full-JSON revision snapshots as rev_NNN.json files in a folder. Numbering is
/// sequential and collision-safe (FileMode.CreateNew + retry), so concurrent writers in a shared
/// folder never clobber each other's snapshot. Knows nothing about masterlists vs models — it only
/// sees a folder and JSON strings.
/// </summary>
public sealed class RevisionStore
{
    private const string FilePrefix = "rev_";
    private const string FileExtension = ".json";
    private const int MaxAllocationAttempts = 50;

    /// <summary>Writes <paramref name="jsonContent"/> as the next rev_NNN.json and returns its number.</summary>
    public int WriteSnapshot(string revHistFolder, string jsonContent)
    {
        Directory.CreateDirectory(revHistFolder);
        for (int attempt = 0; attempt < MaxAllocationAttempts; attempt++)
        {
            int next = NextNumber(revHistFolder);
            var path = Path.Combine(revHistFolder, $"{FilePrefix}{next:000}{FileExtension}");
            try
            {
                using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(fs);
                writer.Write(jsonContent);
                return next;
            }
            catch (IOException)
            {
                // Another writer grabbed this number between our scan and create — rescan and retry.
            }
        }
        throw new IOException(
            $"Could not allocate a revision number in '{revHistFolder}' after {MaxAllocationAttempts} attempts.");
    }

    /// <summary>Lists revisions ascending by number; date comes from each snapshot's metadata.</summary>
    public IReadOnlyList<RevisionInfo> List(string revHistFolder)
    {
        if (!Directory.Exists(revHistFolder)) return Array.Empty<RevisionInfo>();

        var list = new List<RevisionInfo>();
        foreach (var path in Directory.EnumerateFiles(revHistFolder, $"{FilePrefix}*{FileExtension}"))
        {
            var num = ParseNumber(Path.GetFileNameWithoutExtension(path));
            if (num == null) continue;
            list.Add(new RevisionInfo(num.Value, ReadDate(path), path));
        }
        return list.OrderBy(r => r.Number).ToList();
    }

    public string ReadSnapshot(string revHistFolder, int number) =>
        File.ReadAllText(Path.Combine(revHistFolder, $"{FilePrefix}{number:000}{FileExtension}"));

    private int NextNumber(string revHistFolder)
    {
        int max = 0;
        foreach (var path in Directory.EnumerateFiles(revHistFolder, $"{FilePrefix}*{FileExtension}"))
        {
            var num = ParseNumber(Path.GetFileNameWithoutExtension(path));
            if (num != null && num.Value > max) max = num.Value;
        }
        return max + 1;
    }

    private static int? ParseNumber(string fileNameNoExt)
    {
        if (!fileNameNoExt.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(fileNameNoExt.Substring(FilePrefix.Length), out var n) ? n : (int?)null;
    }

    private static DateTimeOffset ReadDate(string path)
    {
        try
        {
            var ml = JsonSerializer.Deserialize<PfmeaMasterList>(File.ReadAllText(path), RevisionJson.Options);
            if (ml != null && ml.Metadata.LastModifiedAt != default) return ml.Metadata.LastModifiedAt;
        }
        catch { /* fall back to mtime below */ }
        return new DateTimeOffset(File.GetLastWriteTimeUtc(path));
    }
}
```

- [ ] **Step 6: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RevisionStoreTests"`
Expected: PASS (5 tests).

- [ ] **Step 7: Commit**

```bash
git add src/Pfmea.Services/Revisions/RevisionJson.cs src/Pfmea.Services/Revisions/RevisionInfo.cs src/Pfmea.Services/Revisions/RevisionStore.cs tests/Pfmea.Tests/RevisionStoreTests.cs
git commit -m "feat(history): add RevisionStore with collision-safe rev_NNN snapshots"
```

---

### Task 3: AuditLog + AuditEntry + AuditContext

**Files:**
- Create: `src/Pfmea.Services/Revisions/AuditEntry.cs`
- Create: `src/Pfmea.Services/Revisions/AuditContext.cs`
- Create: `src/Pfmea.Services/Revisions/AuditLog.cs`
- Test: `tests/Pfmea.Tests/AuditLogTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/AuditLogTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class AuditLogTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;
    private readonly AuditLog _log = new();

    public AuditLogTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "Audit_" + Guid.NewGuid().ToString("N"));
        _path = Path.Combine(_dir, "audit_log.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static AuditEntry Entry(string action, int rev, params string[] affected) =>
        new(DateTimeOffset.Now, "tester", action, "target", "details", affected, rev);

    [Fact]
    public void Read_MissingFile_ReturnsEmpty()
    {
        _log.Read(_path).Should().BeEmpty();
    }

    [Fact]
    public void Append_CreatesFileAndAccumulatesInOrder()
    {
        _log.Append(_path, Entry("Create Process Item", 1));
        _log.Append(_path, Entry("Update Process Item", 2, "Model_A", "Model_B"));

        var entries = _log.Read(_path);
        entries.Should().HaveCount(2);
        entries[0].Action.Should().Be("Create Process Item");
        entries[1].Action.Should().Be("Update Process Item");
        entries[1].Revision.Should().Be(2);
        entries[1].AffectedModels.Should().BeEquivalentTo(new[] { "Model_A", "Model_B" });
    }

    [Fact]
    public void Append_SerializesCamelCase()
    {
        _log.Append(_path, Entry("Rebuild Model", 5));
        var raw = File.ReadAllText(_path);
        raw.Should().Contain("\"action\"").And.Contain("\"affectedModels\"").And.Contain("\"revision\"");
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~AuditLogTests"`
Expected: FAIL to compile — `AuditEntry` / `AuditLog` do not exist.

- [ ] **Step 3: Create the AuditEntry record**

Create `src/Pfmea.Services/Revisions/AuditEntry.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>One human-readable audit-trail entry. Stored as an element of audit_log.json.</summary>
public sealed record AuditEntry(
    DateTimeOffset Timestamp,
    string User,
    string Action,
    string Target,
    string Details,
    IReadOnlyList<string> AffectedModels,
    int Revision);
```

- [ ] **Step 4: Create the AuditContext record**

Create `src/Pfmea.Services/Revisions/AuditContext.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>What a caller supplies to describe an action; the save layer stamps timestamp, user and
/// revision number to turn this into a full <see cref="AuditEntry"/>.</summary>
public sealed record AuditContext(
    string Action,
    string Target,
    string Details,
    IReadOnlyList<string>? AffectedModels = null);
```

- [ ] **Step 5: Create the AuditLog**

Create `src/Pfmea.Services/Revisions/AuditLog.cs`:

```csharp
using System.Text.Json;
using Pfmea.Services.Storage;

namespace Pfmea.Services.Revisions;

/// <summary>Append-only reader/writer for an audit_log.json (a JSON array of <see cref="AuditEntry"/>).
/// Writes atomically via the shared <see cref="JsonBackupStore"/>; a missing or unreadable file reads
/// as empty.</summary>
public sealed class AuditLog
{
    public IReadOnlyList<AuditEntry> Read(string auditPath)
    {
        if (!File.Exists(auditPath)) return Array.Empty<AuditEntry>();
        try
        {
            var entries = JsonSerializer.Deserialize<List<AuditEntry>>(
                File.ReadAllText(auditPath), RevisionJson.Options);
            return entries ?? new List<AuditEntry>();
        }
        catch
        {
            return Array.Empty<AuditEntry>();
        }
    }

    public void Append(string auditPath, AuditEntry entry)
    {
        var entries = new List<AuditEntry>(Read(auditPath)) { entry };
        var json = JsonSerializer.Serialize(entries, RevisionJson.Options);
        JsonBackupStore.WriteAtomic(auditPath, json); // creates the directory + atomic move
    }
}
```

- [ ] **Step 6: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~AuditLogTests"`
Expected: PASS (3 tests). If the round-trip of `AffectedModels` fails, change the record property type from `IReadOnlyList<string>` to `List<string>` in both `AuditEntry` and the test helper — but .NET 8 System.Text.Json binds `IReadOnlyList<string>` constructor parameters, so it should pass as written.

- [ ] **Step 7: Commit**

```bash
git add src/Pfmea.Services/Revisions/AuditEntry.cs src/Pfmea.Services/Revisions/AuditContext.cs src/Pfmea.Services/Revisions/AuditLog.cs tests/Pfmea.Tests/AuditLogTests.cs
git commit -m "feat(history): add AuditLog + AuditEntry/AuditContext records"
```

---

### Task 4: HistoryService + IHistoryService

**Files:**
- Create: `src/Pfmea.Services/Revisions/IHistoryService.cs`
- Create: `src/Pfmea.Services/Revisions/HistoryService.cs`
- Test: `tests/Pfmea.Tests/HistoryServiceTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/HistoryServiceTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class HistoryServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "Cust";
    private readonly PathContext _ctx;
    private readonly HistoryService _history;

    public HistoryServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "History_" + Guid.NewGuid().ToString("N"));
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _history = new HistoryService(_ctx, new RevisionStore(), new AuditLog());
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void RecordMasterlistRevision_SnapshotsLiveJsonByteForByte()
    {
        // Save a live masterlist via the repository so the on-disk JSON exists.
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = new PfmeaMasterList { Customer = _customer };
        repo.Save(ml).IsSuccess.Should().BeTrue();
        var live = File.ReadAllText(_ctx.Paths.PfmeaJsonPath(_customer));

        var rev = _history.RecordMasterlistRevision(_customer);

        rev.Should().Be(1);
        var snapshot = File.ReadAllText(
            Path.Combine(_ctx.Paths.MasterlistRevHistFolder(_customer), "rev_001.json"));
        snapshot.Should().Be(live);
    }

    [Fact]
    public void RecordMasterlistRevision_NoLiveJson_ReturnsZero()
    {
        _history.RecordMasterlistRevision(_customer).Should().Be(0);
    }

    [Fact]
    public void RecordModelRevision_WritesUnderPerModelFolder()
    {
        var repo = new ModelRepository(_ctx);
        repo.Save(_customer, "Model_A", new PfmeaMasterList { Customer = _customer })
            .IsSuccess.Should().BeTrue();

        var rev = _history.RecordModelRevision(_customer, "Model_A");

        rev.Should().Be(1);
        File.Exists(Path.Combine(_ctx.Paths.ModelRevHistFolder(_customer, "Model_A"), "rev_001.json"))
            .Should().BeTrue();
    }

    [Fact]
    public void AppendAndReadMasterlistAudit_RoundTrips()
    {
        _history.AppendMasterlistAudit(_customer, new AuditEntry(
            DateTimeOffset.Now, "tester", "Update Cover Page", "Cover", "Cover updated",
            Array.Empty<string>(), 3));

        _history.ReadMasterlistAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Update Cover Page");
    }

    [Fact]
    public void ListMasterlistRevisions_ReturnsWrittenSnapshots()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        repo.Save(new PfmeaMasterList { Customer = _customer });
        _history.RecordMasterlistRevision(_customer);
        _history.RecordMasterlistRevision(_customer);

        _history.ListMasterlistRevisions(_customer).Select(r => r.Number)
            .Should().Equal(1, 2);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~HistoryServiceTests"`
Expected: FAIL to compile — `HistoryService` / `IHistoryService` do not exist.

- [ ] **Step 3: Create the interface**

Create `src/Pfmea.Services/Revisions/IHistoryService.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>
/// Records revision snapshots and audit entries for the Masterlist and individual models, and reads
/// them back for the Revision History UI. Snapshots are taken from the already-saved live JSON, so a
/// revision is byte-for-byte what is on disk.
/// </summary>
public interface IHistoryService
{
    int RecordMasterlistRevision(string customer);
    void AppendMasterlistAudit(string customer, AuditEntry entry);
    int RecordModelRevision(string customer, string modelName);
    void AppendModelAudit(string customer, AuditEntry entry);

    IReadOnlyList<RevisionInfo> ListMasterlistRevisions(string customer);
    IReadOnlyList<RevisionInfo> ListModelRevisions(string customer, string modelName);
    IReadOnlyList<AuditEntry> ReadMasterlistAudit(string customer);
    IReadOnlyList<AuditEntry> ReadModelAudit(string customer);
}
```

- [ ] **Step 4: Create the implementation**

Create `src/Pfmea.Services/Revisions/HistoryService.cs`:

```csharp
using Pfmea.Services.Common;

namespace Pfmea.Services.Revisions;

public sealed class HistoryService : IHistoryService
{
    private readonly PathContext _pathContext;
    private readonly RevisionStore _revisions;
    private readonly AuditLog _audit;

    private AppPaths Paths => _pathContext.Paths;

    public HistoryService(PathContext pathContext, RevisionStore revisions, AuditLog audit)
    {
        _pathContext = pathContext;
        _revisions = revisions;
        _audit = audit;
    }

    public int RecordMasterlistRevision(string customer)
    {
        var live = Paths.PfmeaJsonPath(customer);
        if (!File.Exists(live)) return 0;
        return _revisions.WriteSnapshot(Paths.MasterlistRevHistFolder(customer), File.ReadAllText(live));
    }

    public void AppendMasterlistAudit(string customer, AuditEntry entry) =>
        _audit.Append(Paths.MasterlistAuditLogPath(customer), entry);

    public int RecordModelRevision(string customer, string modelName)
    {
        var live = Paths.ModelJsonPath(customer, modelName);
        if (!File.Exists(live)) return 0;
        return _revisions.WriteSnapshot(Paths.ModelRevHistFolder(customer, modelName), File.ReadAllText(live));
    }

    public void AppendModelAudit(string customer, AuditEntry entry) =>
        _audit.Append(Paths.ModelsAuditLogPath(customer), entry);

    public IReadOnlyList<RevisionInfo> ListMasterlistRevisions(string customer) =>
        _revisions.List(Paths.MasterlistRevHistFolder(customer));

    public IReadOnlyList<RevisionInfo> ListModelRevisions(string customer, string modelName) =>
        _revisions.List(Paths.ModelRevHistFolder(customer, modelName));

    public IReadOnlyList<AuditEntry> ReadMasterlistAudit(string customer) =>
        _audit.Read(Paths.MasterlistAuditLogPath(customer));

    public IReadOnlyList<AuditEntry> ReadModelAudit(string customer) =>
        _audit.Read(Paths.ModelsAuditLogPath(customer));
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~HistoryServiceTests"`
Expected: PASS (5 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Pfmea.Services/Revisions/IHistoryService.cs src/Pfmea.Services/Revisions/HistoryService.cs tests/Pfmea.Tests/HistoryServiceTests.cs
git commit -m "feat(history): add HistoryService orchestrating revisions + audit"
```

---

### Task 5: Register history services in DI

**Files:**
- Modify: `src/Pfmea.App/Services/ServiceRegistration.cs`

- [ ] **Step 1: Add the registrations**

In `src/Pfmea.App/Services/ServiceRegistration.cs`, add `using Pfmea.Services.Revisions;` to the usings, then register the three services just before `services.AddSingleton<ISyncService, SyncService>();`:

```csharp
        services.AddSingleton<RevisionStore>();
        services.AddSingleton<AuditLog>();
        services.AddSingleton<IHistoryService, HistoryService>();
```

- [ ] **Step 2: Build to verify it compiles**

Run: `dotnet build`
Expected: `Build succeeded`, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Pfmea.App/Services/ServiceRegistration.cs
git commit -m "chore(history): register RevisionStore/AuditLog/HistoryService in DI"
```

---

### Task 6: Wire revision + audit into ModelService

**Files:**
- Modify: `src/Pfmea.Services/Models/IModelService.cs` (SaveModel signature)
- Modify: `src/Pfmea.Services/Models/ModelService.cs` (ctor, SaveModel, ImportFromXlsx, DeleteModel)
- Test: `tests/Pfmea.Tests/ModelServiceHistoryTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/ModelServiceHistoryTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Models;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Xunit;

namespace Pfmea.Tests;

public class ModelServiceHistoryTests : IDisposable
{
    private readonly string _root;
    private readonly string _customer = "M1";
    private readonly PathContext _ctx;
    private readonly ModelRepository _repo;
    private readonly HistoryService _history;
    private readonly ModelService _service;

    private static string SampleXlsx => Path.Combine(
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")),
        "PPAP", "M1", "Masterlist", "PFMEA", "m1_pfmea_pi_masterlist.xlsx");

    public ModelServiceHistoryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ModelHist_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ctx = new PathContext();
        _ctx.SetRoot(_root);
        _repo = new ModelRepository(_ctx);
        _history = new HistoryService(_ctx, new RevisionStore(), new AuditLog());
        _service = new ModelService(_repo, new JsonPfmeaRepository(_ctx),
            new ClosedXmlExcelReader(), new ClosedXmlExcelWriter(), _ctx, _history);
        Directory.CreateDirectory(_ctx.Paths.ModelFilesFolder(_customer));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string SetUpMasterlistTemplate()
    {
        var mlFolder = _ctx.Paths.PfmeaFolder(_customer);
        Directory.CreateDirectory(mlFolder);
        var mlXlsx = Path.Combine(mlFolder, "m1_masterlist.xlsx");
        File.Copy(SampleXlsx, mlXlsx, overwrite: true);
        return mlXlsx;
    }

    private static PfmeaMasterList SampleModel(string customer)
    {
        var ml = new PfmeaMasterList { Customer = customer };
        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "A10", Name = "Place" });
        return ml;
    }

    [Fact]
    public void SaveModel_FirstSave_CreatesRevisionOne()
    {
        if (!File.Exists(SampleXlsx)) return;
        var template = SetUpMasterlistTemplate();

        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer),
            new AuditContext("Create Model", "Model_A", "Created")).IsSuccess.Should().BeTrue();

        _history.ListModelRevisions(_customer, "Model_A").Select(r => r.Number).Should().Equal(1);
        _history.ReadModelAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Create Model");
    }

    [Fact]
    public void SaveModel_WithoutAuditContext_RecordsRevisionButNoAuditEntry()
    {
        if (!File.Exists(SampleXlsx)) return;
        var template = SetUpMasterlistTemplate();

        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer))
            .IsSuccess.Should().BeTrue();

        _history.ListModelRevisions(_customer, "Model_A").Should().ContainSingle();
        _history.ReadModelAudit(_customer).Should().BeEmpty();
    }

    [Fact]
    public void DeleteModel_WritesAuditEntry_NoNewRevision()
    {
        if (!File.Exists(SampleXlsx)) return;
        var template = SetUpMasterlistTemplate();
        _service.SaveModel(_customer, "Model_A", template, SampleModel(_customer)); // rev 1, no audit

        _service.DeleteModel(_customer, "Model_A").IsSuccess.Should().BeTrue();

        _history.ListModelRevisions(_customer, "Model_A").Should().ContainSingle(); // still just rev 1
        _history.ReadModelAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Delete Model");
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelServiceHistoryTests"`
Expected: FAIL to compile — `ModelService` has no 6-arg constructor and `SaveModel` has no `AuditContext` overload.

- [ ] **Step 3: Update the interface**

In `src/Pfmea.Services/Models/IModelService.cs`, add `using Pfmea.Services.Revisions;` to the usings and replace the `SaveModel` signature:

```csharp
    /// <summary>
    /// Writes the model JSON and generates {name}.xlsx by copying the Masterlist template then filling
    /// in the model rows. On success records a model revision snapshot; when <paramref name="audit"/>
    /// is supplied, also appends a models-audit entry (propagation passes null → revision only).
    /// </summary>
    Result SaveModel(string customer, string modelName, string masterlistXlsxPath,
        PfmeaMasterList model, AuditContext? audit = null);
```

- [ ] **Step 4: Update ModelService — usings, ctor, field**

In `src/Pfmea.Services/Models/ModelService.cs`, add `using Pfmea.Services.Revisions;`. Add the field and an optional constructor parameter (DI supplies the real service; the default keeps the existing 5-arg test constructions compiling):

```csharp
    private readonly PathContext _pathContext;
    private readonly IHistoryService? _history;

    private AppPaths Paths => _pathContext.Paths;

    public ModelService(
        IModelRepository repo,
        IPfmeaRepository masterlistRepo,
        IExcelReader reader,
        IExcelWriter writer,
        PathContext pathContext,
        IHistoryService? history = null)
    {
        _repo = repo;
        _masterlistRepo = masterlistRepo;
        _reader = reader;
        _writer = writer;
        _pathContext = pathContext;
        _history = history;
    }
```

- [ ] **Step 5: Update SaveModel to record revision + optional audit**

Replace the `SaveModel` method body's signature and its tail (the final `return _writer.Write(...)`):

```csharp
    public Result SaveModel(string customer, string modelName, string masterlistXlsxPath,
        PfmeaMasterList model, AuditContext? audit = null)
    {
        var now = DateTimeOffset.UtcNow;
        if (model.Metadata.CreatedAt == default) model.Metadata.CreatedAt = now;
        model.Metadata.LastModifiedAt = now;

        // 1) JSON is the source of truth — commit it first.
        var saveJson = _repo.Save(customer, modelName, model);
        if (!saveJson.IsSuccess) return saveJson;

        // 2) Generate the Excel by copying the Masterlist template, then filling in the model rows.
        if (string.IsNullOrWhiteSpace(masterlistXlsxPath) || !File.Exists(masterlistXlsxPath))
            return Result.Fail(ErrorCode.XlsxNotFound,
                "Model JSON saved, but the Masterlist Excel template was not found, so the model Excel was not generated.");

        var modelXlsx = Paths.ModelXlsxPath(customer, modelName);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(modelXlsx)!);
            CopyWithRetry(masterlistXlsxPath, modelXlsx);
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Model JSON saved, but copying the Excel template failed: {ex.Message}");
        }

        var writeRes = _writer.Write(model, modelXlsx);

        // 3) On a fully successful save, snapshot a revision (always) and append an audit entry (only
        //    when the caller described the action). Propagation passes audit=null → revision only.
        if (writeRes.IsSuccess && _history != null)
        {
            var rev = _history.RecordModelRevision(customer, modelName);
            if (audit != null)
                _history.AppendModelAudit(customer, new AuditEntry(
                    DateTimeOffset.Now, Environment.UserName, audit.Action, audit.Target, audit.Details,
                    audit.AffectedModels ?? Array.Empty<string>(), rev));
        }

        return writeRes;
    }
```

- [ ] **Step 6: Update ImportFromXlsx to label the rebuild**

In `ImportFromXlsx`, change the final line:

```csharp
        return SaveModel(customer, name, templatePath, model,
            new AuditContext("Rebuild Model", name, "Rebuilt from Masterlist"));
```

- [ ] **Step 7: Update DeleteModel to append a Delete audit entry**

Replace the `DeleteModel` method:

```csharp
    public Result DeleteModel(string customer, string modelName)
    {
        var del = _repo.Delete(customer, modelName);
        try
        {
            var xlsx = Paths.ModelXlsxPath(customer, modelName);
            if (File.Exists(xlsx)) File.Delete(xlsx);
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, $"Model JSON removed, but deleting the Excel failed: {ex.Message}");
        }

        // No new revision (nothing to snapshot post-delete); the model's rev_hist is left as history.
        if (del.IsSuccess && _history != null)
            _history.AppendModelAudit(customer, new AuditEntry(
                DateTimeOffset.Now, Environment.UserName, "Delete Model", modelName, "Model deleted",
                Array.Empty<string>(), 0));

        return del;
    }
```

- [ ] **Step 8: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelServiceHistoryTests"`
Expected: PASS (3 tests).

- [ ] **Step 9: Run the full model test suite to confirm no regressions**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~ModelStorageTests|FullyQualifiedName~ModelPropagationTests|FullyQualifiedName~ModelReconcileTests"`
Expected: PASS (all existing model tests still green — the optional `history` param defaults to null in those fixtures, preserving legacy behaviour).

- [ ] **Step 10: Commit**

```bash
git add src/Pfmea.Services/Models/IModelService.cs src/Pfmea.Services/Models/ModelService.cs tests/Pfmea.Tests/ModelServiceHistoryTests.cs
git commit -m "feat(history): record model revisions + audit in ModelService.SaveModel"
```

---

### Task 7: Label model create/update from the edit window

**Files:**
- Modify: `src/Pfmea.App/ViewModels/ModelCreationViewModel.cs`

- [ ] **Step 1: Pass an AuditContext from SaveAsModel**

In `src/Pfmea.App/ViewModels/ModelCreationViewModel.cs`, add `using Pfmea.Services.Revisions;` to the usings, then change the `_modelService.SaveModel(...)` call inside `SaveAsModel()`:

```csharp
        var action = _isExistingModel ? "Update Model" : "Create Model";
        var detail = _isExistingModel ? "Model updated from the edit window" : "Model created";
        var res = _modelService.SaveModel(_customer, ModelName, _masterlistXlsxPath, _draft,
            new AuditContext(action, ModelName, detail));
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Save failed.", "Save As Model",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
```

- [ ] **Step 2: Build to verify it compiles**

Run: `dotnet build`
Expected: `Build succeeded`, 0 errors.

- [ ] **Step 3: Commit**

```bash
git add src/Pfmea.App/ViewModels/ModelCreationViewModel.cs
git commit -m "feat(history): label model create/update audit from the edit window"
```

---

### Task 8: Masterlist revision + audit wiring in MainViewModel

**Files:**
- Modify: `src/Pfmea.App/ViewModels/MainViewModel.cs`

- [ ] **Step 1: Inject IHistoryService**

In `src/Pfmea.App/ViewModels/MainViewModel.cs`, add `using Pfmea.Services.Revisions;`. Add a field and constructor parameter, store it, and pass it into the `ModelsTabViewModel` construction.

Add the field beside the other `private readonly` services:
```csharp
    private readonly IHistoryService _history;
```

Add the parameter to the constructor signature (after `IEditLockService lockService`):
```csharp
        IEditLockService lockService,
        IHistoryService history,
        PathContext pathContext,
        UserSettings settings)
```

Assign it near the other assignments:
```csharp
        _history = history;
```

Change the `ModelsTab` construction to pass `_history` (this matches the updated `ModelsTabViewModel` ctor from Task 11):
```csharp
        ModelsTab = new ModelsTabViewModel(_modelService, _repo, _reader, _pathContext, _lockService, _history);
```

- [ ] **Step 2: Add a SaveMasterlist(AuditContext) overload**

Just below the existing parameterless `SaveMasterlist()` method, add:

```csharp
    /// <summary>Saves the Masterlist, then (on success) snapshots a revision and appends an audit
    /// entry describing the action. The parameterless overload stays snapshot-free for load-time
    /// auto-imports that must not create revisions.</summary>
    private Result SaveMasterlist(AuditContext audit)
    {
        var res = SaveMasterlist();
        if (!res.IsSuccess || SelectedCustomer == null) return res;

        var rev = _history.RecordMasterlistRevision(SelectedCustomer);
        _history.AppendMasterlistAudit(SelectedCustomer, new AuditEntry(
            DateTimeOffset.Now, Environment.UserName, audit.Action, audit.Target, audit.Details,
            audit.AffectedModels ?? Array.Empty<string>(), rev));
        return res;
    }
```

- [ ] **Step 3: Point the five handlers at the audited overload**

Update each handler's `SaveMasterlist()` call to pass an `AuditContext`:

In `PersistCoverChanges` — replace `var saveRes = SaveMasterlist();` with:
```csharp
        var saveRes = SaveMasterlist(new AuditContext("Update Cover Page", "Cover", "Cover updated"));
```

In `PersistProcessItemRows` — replace `var saveRes = SaveMasterlist();` with:
```csharp
        var saveRes = SaveMasterlist(new AuditContext(
            "Update Process Item", $"{sheetKey} • {item.Code} {item.Name}",
            $"Now {editedRows.Count} row{(editedRows.Count == 1 ? "" : "s")}", affected));
```

In `CreateProcessItem` — replace `var saveRes = SaveMasterlist();` with:
```csharp
        var saveRes = SaveMasterlist(new AuditContext(
            "Create Process Item", $"{sheetKey} • {item.Code} {item.Name}",
            $"Added with {rows.Count} row{(rows.Count == 1 ? "" : "s")}"));
```

In `DeleteProcessItemFromSheet` — replace `var saveRes = SaveMasterlist();` with:
```csharp
        var saveRes = SaveMasterlist(new AuditContext(
            "Delete Process Item", $"{sheetKey} • {item.Code} {item.Name}",
            affected.Count > 0 ? $"Removed (and from {affected.Count} model(s))" : "Removed", affected));
```

In `MoveProcessItem` — replace `var saveRes = SaveMasterlist();` with:
```csharp
        var saveRes = SaveMasterlist(new AuditContext(
            "Reorder Process Items", $"{sheetKey} • {item.Code}",
            direction < 0 ? "Moved up" : "Moved down"));
```

- [ ] **Step 4: Build to verify it compiles**

Run: `dotnet build`
Expected: `Build succeeded`, 0 errors. (`ModelsTabViewModel`'s 6-arg ctor lands in Task 11; if building before Task 11, temporarily expect a ctor-arity error there — but since this plan runs in order, do Task 11 right after. To keep this task self-contained, proceed to Step 5 only after Task 11's ctor change is in. If executing strictly task-by-task, swap the order of Tasks 8 and 11, or apply Task 11 Step 1 first.)

> **Execution note:** Tasks 8 and 11 are mutually dependent at the `ModelsTabViewModel` constructor. Apply **Task 11 Step 1** (add the `IHistoryService` ctor param to `ModelsTabViewModel`) before building Task 8. The commits can still be separate.

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.App/ViewModels/MainViewModel.cs
git commit -m "feat(history): snapshot masterlist revisions + audit on every tracked edit"
```

---

### Task 9: Relative-time formatter

> **Why this lives in `Pfmea.Services`, not `Pfmea.App`:** the test project targets `net8.0` and
> references only `Pfmea.Domain` + `Pfmea.Services`. It cannot reference the WPF `Pfmea.App`
> (`net8.0-windows`). All unit-tested revision logic therefore lives in `Pfmea.Services`; the App layer
> only holds the thin WPF view-model/window.

**Files:**
- Create: `src/Pfmea.Services/Revisions/RelativeTime.cs`
- Test: `tests/Pfmea.Tests/RelativeTimeTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/RelativeTimeTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RelativeTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 5, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(30, "just now")]      // < 1 minute
    [InlineData(60, "1m ago")]
    [InlineData(600, "10m ago")]
    [InlineData(3600, "1h ago")]
    [InlineData(14400, "4h ago")]
    public void Format_ShortSpans(int secondsAgo, string expected)
    {
        RelativeTime.Format(Now.AddSeconds(-secondsAgo), Now).Should().Be(expected);
    }

    [Fact]
    public void Format_Days()
    {
        RelativeTime.Format(Now.AddDays(-2), Now).Should().Be("2d ago");
    }

    [Fact]
    public void Format_MonthsAndDays()
    {
        RelativeTime.Format(Now.AddDays(-33), Now).Should().Be("1mo 3d ago");
    }

    [Fact]
    public void Format_WholeMonths()
    {
        RelativeTime.Format(Now.AddDays(-60), Now).Should().Be("2mo ago");
    }

    [Fact]
    public void Format_FutureClampsToJustNow()
    {
        RelativeTime.Format(Now.AddMinutes(5), Now).Should().Be("just now");
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RelativeTimeTests"`
Expected: FAIL to compile — `RelativeTime` does not exist.

- [ ] **Step 3: Create the formatter**

Create `src/Pfmea.Services/Revisions/RelativeTime.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>Formats a timestamp as a short, human-readable "time ago" string for the Revision History
/// list (e.g. "10m ago", "4h ago", "2d ago", "1mo 3d ago"). Months are approximated as 30 days.</summary>
public static class RelativeTime
{
    public static string Format(DateTimeOffset when, DateTimeOffset now)
    {
        var span = now - when;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;

        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";

        int days = (int)span.TotalDays;
        if (days < 30) return $"{days}d ago";

        int months = days / 30;
        int remDays = days % 30;
        return remDays > 0 ? $"{months}mo {remDays}d ago" : $"{months}mo ago";
    }
}
```

- [ ] **Step 4: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RelativeTimeTests"`
Expected: PASS (10 cases).

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.Services/Revisions/RelativeTime.cs tests/Pfmea.Tests/RelativeTimeTests.cs
git commit -m "feat(history): add RelativeTime 'time ago' formatter"
```

---

### Task 10: RevisionRow DTO + RevisionProjection (ordering, filtering, labels)

The list ordering, date-range filtering, and label formatting ("Rev 001", date, "X ago") are pure
logic, so they live in `Pfmea.Services` and are fully unit-tested. The App view-model (Task 11) is a
thin observable shell over this.

**Files:**
- Create: `src/Pfmea.Services/Revisions/RevisionRow.cs`
- Create: `src/Pfmea.Services/Revisions/RevisionProjection.cs`
- Test: `tests/Pfmea.Tests/RevisionProjectionTests.cs`

- [ ] **Step 1: Write the failing test**

Create `tests/Pfmea.Tests/RevisionProjectionTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionProjectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 5, 12, 0, 0, TimeSpan.Zero);
    private static RevisionInfo Rev(int n, DateTimeOffset date) => new(n, date, $"rev_{n:000}.json");

    [Fact]
    public void Build_OrdersNewestFirst_AndLabels()
    {
        var rows = RevisionProjection.Build(new[]
        {
            Rev(1, new DateTimeOffset(2026, 6, 4, 12, 0, 0, TimeSpan.Zero)),
            Rev(2, new DateTimeOffset(2026, 6, 5, 11, 0, 0, TimeSpan.Zero)),
        }, from: null, to: null, now: Now);

        rows.Select(r => r.RevisionLabel).Should().Equal("Rev 002", "Rev 001");
        rows[0].DateLabel.Should().Be("2026-06-05 11:00");
        rows[0].StatusLabel.Should().Be("1h ago");
        rows[1].StatusLabel.Should().Be("1d ago");
    }

    [Fact]
    public void Build_FiltersByInclusiveDateRange()
    {
        var rows = RevisionProjection.Build(new[]
        {
            Rev(1, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Rev(2, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)),
            Rev(3, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)),
        }, from: new DateTime(2026, 5, 1), to: new DateTime(2026, 7, 1), now: Now);

        rows.Select(r => r.Number).Should().Equal(2);
    }

    [Fact]
    public void Build_EmptyInput_ReturnsEmpty()
    {
        RevisionProjection.Build(Array.Empty<RevisionInfo>(), null, null, Now).Should().BeEmpty();
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RevisionProjectionTests"`
Expected: FAIL to compile — `RevisionRow` / `RevisionProjection` do not exist.

- [ ] **Step 3: Create the row DTO**

Create `src/Pfmea.Services/Revisions/RevisionRow.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>A presentation-ready revision row for the history table.</summary>
public sealed record RevisionRow(int Number, string RevisionLabel, string DateLabel, string StatusLabel);
```

- [ ] **Step 4: Create the projection**

Create `src/Pfmea.Services/Revisions/RevisionProjection.cs`:

```csharp
using System.Collections.Generic;
using System.Linq;

namespace Pfmea.Services.Revisions;

/// <summary>Pure projection of revisions into table rows: newest first, optional inclusive date-range
/// filter, and label formatting. Date is rendered in the snapshot's own offset (deterministic).</summary>
public static class RevisionProjection
{
    public static IReadOnlyList<RevisionRow> Build(
        IReadOnlyList<RevisionInfo> revisions, DateTime? from, DateTime? to, DateTimeOffset now)
    {
        var rows = new List<RevisionRow>();
        foreach (var info in revisions.OrderByDescending(r => r.Number))
        {
            var date = info.Date.Date; // wall date in the snapshot's own offset
            if (from != null && date < from.Value.Date) continue;
            if (to != null && date > to.Value.Date) continue;
            rows.Add(new RevisionRow(
                info.Number,
                $"Rev {info.Number:000}",
                info.Date.ToString("yyyy-MM-dd HH:mm"),
                RelativeTime.Format(info.Date, now)));
        }
        return rows;
    }
}
```

- [ ] **Step 5: Run the test to verify it passes**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RevisionProjectionTests"`
Expected: PASS (3 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Pfmea.Services/Revisions/RevisionRow.cs src/Pfmea.Services/Revisions/RevisionProjection.cs tests/Pfmea.Tests/RevisionProjectionTests.cs
git commit -m "feat(history): add RevisionProjection (ordering, filtering, labels)"
```

---

### Task 11: RevisionHistoryWindow + view-model + per-model History button

**Files:**
- Create: `src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs`
- Create: `src/Pfmea.App/Views/RevisionHistoryWindow.xaml`
- Create: `src/Pfmea.App/Views/RevisionHistoryWindow.xaml.cs`
- Modify: `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs` (ctor param + History command)
- Modify: `src/Pfmea.App/Views/Sections/ModelsTabView.xaml` (History button)

This task has no unit test — the view-model is a thin observable shell over the already-tested
`RevisionProjection`, and the window is pure WPF. Verified by build + the manual checks in Task 13.

- [ ] **Step 1: Add the IHistoryService ctor param to ModelsTabViewModel**

In `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`, add `using Pfmea.Services.Revisions;`. Add a field, constructor parameter, and assignment:

```csharp
    private readonly IEditLockService _lockService;
    private readonly IHistoryService _history;
```

```csharp
    public ModelsTabViewModel(
        IModelService models, IPfmeaRepository masterlistRepo,
        IExcelReader reader, PathContext pathContext, IEditLockService lockService,
        IHistoryService history)
    {
        _models = models;
        _masterlistRepo = masterlistRepo;
        _reader = reader;
        _pathContext = pathContext;
        _lockService = lockService;
        _history = history;
    }
```

- [ ] **Step 2: Add the HistoryCommand notify + command**

Add `[NotifyCanExecuteChangedFor(nameof(HistoryCommand))]` to the `_selectedModel` property's attribute list (beside the existing `ViewCommand`/`EditCommand` notifies):

```csharp
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ViewCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand))]
    [NotifyCanExecuteChangedFor(nameof(HistoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckSyncCommand))]
    private ModelRowViewModel? _selectedModel;
```

Add the command (place it next to `View()`):

```csharp
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void History()
    {
        if (SelectedModel == null || Customer == null) return;
        var revs = _history.ListModelRevisions(Customer, SelectedModel.Name);
        var vm = new RevisionHistoryViewModel($"{SelectedModel.Name} — Revision History", revs);
        new Pfmea.App.Views.RevisionHistoryWindow(vm) { Owner = Application.Current?.MainWindow }
            .ShowDialog();
    }
```

- [ ] **Step 3: Create the App view-model (thin shell over RevisionProjection)**

Create `src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs`:

```csharp
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Services.Revisions;

namespace Pfmea.App.ViewModels;

/// <summary>
/// Drives the read-only Revision History window: a date-filterable list of revisions (newest first)
/// for either the Masterlist or a single model. All ordering/filtering/formatting is delegated to the
/// tested <see cref="RevisionProjection"/>. Compare/Restore are not implemented yet.
/// </summary>
public partial class RevisionHistoryViewModel : ObservableObject
{
    private readonly IReadOnlyList<RevisionInfo> _all;
    private readonly DateTimeOffset _now;

    public string Title { get; }
    public ObservableCollection<RevisionRow> Revisions { get; } = new();

    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;

    public RevisionHistoryViewModel(string title, IReadOnlyList<RevisionInfo> revisions)
    {
        Title = title;
        _all = revisions;
        _now = DateTimeOffset.Now;
        ApplyFilter();
    }

    partial void OnDateFromChanged(DateTime? value) => ApplyFilter();
    partial void OnDateToChanged(DateTime? value) => ApplyFilter();

    private void ApplyFilter()
    {
        Revisions.Clear();
        foreach (var row in RevisionProjection.Build(_all, DateFrom, DateTo, _now))
            Revisions.Add(row);
    }
}
```

- [ ] **Step 4: Create the window XAML**

Create `src/Pfmea.App/Views/RevisionHistoryWindow.xaml`:

```xml
<Window x:Class="Pfmea.App.Views.RevisionHistoryWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:vm="clr-namespace:Pfmea.App.ViewModels"
        d:DataContext="{d:DesignInstance Type=vm:RevisionHistoryViewModel}"
        xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
        mc:Ignorable="d"
        Title="Revision History"
        Width="760" Height="560"
        MinWidth="560" MinHeight="400"
        WindowStartupLocation="CenterOwner"
        Background="{DynamicResource Bg}"
        FontFamily="{StaticResource Font.Sans}"
        FontSize="13"
        UseLayoutRounding="True"
        TextOptions.TextFormattingMode="Display"
        TextOptions.TextRenderingMode="ClearType">
    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <!-- Header -->
        <Border Grid.Row="0"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="0,0,0,1"
                Padding="24,18,24,18">
            <StackPanel>
                <TextBlock Style="{StaticResource T.SectionLabel}" Margin="0,0,0,4" Text="REVISION HISTORY"/>
                <TextBlock Style="{StaticResource T.Display}" Text="{Binding Title}"/>
            </StackPanel>
        </Border>

        <!-- Toolbar: Compare / Restore (disabled) + date filters -->
        <Grid Grid.Row="1" Margin="24,16,24,8">
            <StackPanel Orientation="Horizontal" HorizontalAlignment="Left">
                <Button Style="{StaticResource Btn.Ghost}" Content="Compare"
                        IsEnabled="False" ToolTip="Coming soon" Margin="0,0,8,0"/>
                <Button Style="{StaticResource Btn.Ghost}" Content="Restore"
                        IsEnabled="False" ToolTip="Coming soon"/>
            </StackPanel>
            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                <TextBlock Text="From" VerticalAlignment="Center" Margin="0,0,6,0"
                           Style="{StaticResource T.Helper}"/>
                <DatePicker SelectedDate="{Binding DateFrom, Mode=TwoWay}" Width="130" Margin="0,0,12,0"/>
                <TextBlock Text="To" VerticalAlignment="Center" Margin="0,0,6,0"
                           Style="{StaticResource T.Helper}"/>
                <DatePicker SelectedDate="{Binding DateTo, Mode=TwoWay}" Width="130"/>
            </StackPanel>
        </Grid>

        <!-- Revision table -->
        <Border Grid.Row="2" Margin="24,8,24,16"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="1" CornerRadius="10">
            <DataGrid Style="{StaticResource Grid.Editor}"
                      ColumnHeaderStyle="{StaticResource GridHeader.Editor}"
                      CellStyle="{StaticResource GridCell.Editor}"
                      ItemsSource="{Binding Revisions}"
                      IsReadOnly="True"
                      AutoGenerateColumns="False"
                      HeadersVisibility="Column">
                <DataGrid.Columns>
                    <DataGridTextColumn Header="Revision" Width="160"
                                        Binding="{Binding RevisionLabel}"
                                        ElementStyle="{StaticResource T.Mono}"/>
                    <DataGridTextColumn Header="Date" Width="*"
                                        Binding="{Binding DateLabel}"
                                        ElementStyle="{StaticResource T.Mono}"/>
                    <DataGridTextColumn Header="Status" Width="160"
                                        Binding="{Binding StatusLabel}"/>
                </DataGrid.Columns>
            </DataGrid>
        </Border>

        <!-- Footer -->
        <Border Grid.Row="3"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="0,1,0,0"
                Padding="24,12,24,12">
            <Button Style="{StaticResource Btn.Default}" Content="Close"
                    HorizontalAlignment="Right" IsCancel="True" Click="OnCloseClick"/>
        </Border>
    </Grid>
</Window>
```

- [ ] **Step 5: Create the window code-behind**

Create `src/Pfmea.App/Views/RevisionHistoryWindow.xaml.cs`:

```csharp
using System.Windows;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

/// <summary>Read-only Revision History window, reused for the Masterlist and a single model.</summary>
public partial class RevisionHistoryWindow : Window
{
    public RevisionHistoryWindow(RevisionHistoryViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
```

- [ ] **Step 6: Add the History button to the Models table**

In `src/Pfmea.App/Views/Sections/ModelsTabView.xaml`, add a History button inside the right-hand `StackPanel` (the one holding View + Edit), before the View button:

```xml
            <StackPanel Orientation="Horizontal"
                        HorizontalAlignment="Right">
                <!-- History opens the read-only revision list for the selected model. -->
                <Button Style="{StaticResource Btn.Ghost}"
                        Content="History"
                        Command="{Binding HistoryCommand}"
                        Margin="0,0,8,0"/>
                <Button Style="{StaticResource Btn.Ghost}"
                        Content="View"
                        Command="{Binding ViewCommand}"
                        Margin="0,0,8,0"/>
                <Button Style="{StaticResource Btn.Ghost}"
                        Content="Edit"
                        Command="{Binding EditCommand}"/>
            </StackPanel>
```

- [ ] **Step 7: Build to verify it compiles**

Run: `dotnet build`
Expected: `Build succeeded`, 0 errors. (MainViewModel from Task 8 now passes `_history` into the 6-arg `ModelsTabViewModel` ctor.)

- [ ] **Step 8: Commit**

```bash
git add src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs src/Pfmea.App/Views/RevisionHistoryWindow.xaml src/Pfmea.App/Views/RevisionHistoryWindow.xaml.cs src/Pfmea.App/ViewModels/ModelsTabViewModel.cs src/Pfmea.App/Views/Sections/ModelsTabView.xaml
git commit -m "feat(history): RevisionHistory window + per-model History button"
```

---

### Task 12: Masterlist "Revision History" button

**Files:**
- Modify: `src/Pfmea.App/ViewModels/MainViewModel.cs` (command)
- Modify: `src/Pfmea.App/MainWindow.xaml` (button beside the Sync pill)

- [ ] **Step 1: Add the open command to MainViewModel**

In `src/Pfmea.App/ViewModels/MainViewModel.cs`, declare the command property beside the other `IRelayCommand` properties:

```csharp
    public IRelayCommand OpenMasterlistHistoryCommand { get; }
```

Initialise it in the constructor next to `SyncCommand`:

```csharp
        OpenMasterlistHistoryCommand = new RelayCommand(OpenMasterlistHistory, () => IsPfmeaActive);
```

Add the handler (place it next to `OpenSync`):

```csharp
    private void OpenMasterlistHistory()
    {
        if (SelectedCustomer == null) return;
        var revs = _history.ListMasterlistRevisions(SelectedCustomer);
        var vm = new RevisionHistoryViewModel("Masterlist — Revision History", revs);
        new Pfmea.App.Views.RevisionHistoryWindow(vm) { Owner = Application.Current?.MainWindow }
            .ShowDialog();
    }
```

Re-evaluate it when the active document changes — in `RefreshActiveDocument`, beside `SyncCommand.NotifyCanExecuteChanged();` add:

```csharp
        OpenMasterlistHistoryCommand.NotifyCanExecuteChanged();
```

- [ ] **Step 2: Add the button beside the Sync pill**

In `src/Pfmea.App/MainWindow.xaml`, the Sync button sits in `Grid.Column="4"` of the header grid (its `ColumnDefinitions` end with `<ColumnDefinition Width="*"/>` then `<ColumnDefinition Width="Auto"/>`). Add one more `Auto` column after the last one:

```xml
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="Auto"/>
                    <ColumnDefinition Width="Auto"/>
```

Then add the button immediately after the closing `</Button>` of the Sync-state button (still inside the header grid), in the new column 6:

```xml
                <!-- Revision History (Masterlist) -->
                <Button Grid.Row="0" Grid.RowSpan="5" Grid.Column="6"
                        VerticalAlignment="Center"
                        Margin="12,0,0,0"
                        Style="{StaticResource Btn.Ghost}"
                        Command="{Binding OpenMasterlistHistoryCommand}"
                        ToolTip="View Masterlist revision history">
                    <StackPanel Orientation="Horizontal">
                        <TextBlock Text="&#x1F557;" VerticalAlignment="Center" Margin="0,0,6,0"/>
                        <TextBlock Text="Revision History" VerticalAlignment="Center"/>
                    </StackPanel>
                </Button>
```

(`&#x1F557;` is the clock emoji; if the theme font renders it poorly, replace the first `TextBlock` with `Text="🕗"` or drop it and keep just the label.)

- [ ] **Step 3: Build to verify it compiles**

Run: `dotnet build`
Expected: `Build succeeded`, 0 errors.

- [ ] **Step 4: Manual smoke check (optional but recommended)**

Run the app (`dotnet run --project src/Pfmea.App`), load a customer's Masterlist, make one row edit + Apply, then click **Revision History** — expect `Rev 001` with today's date and "just now". Open a model's **History** after editing it — expect its own `Rev 001`.

- [ ] **Step 5: Commit**

```bash
git add src/Pfmea.App/ViewModels/MainViewModel.cs src/Pfmea.App/MainWindow.xaml
git commit -m "feat(history): add Masterlist Revision History button"
```

---

### Task 13: Full verification

**Files:** none (verification only).

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build`
Expected: `Build succeeded`, 0 errors, 0 warnings introduced by this work.

- [ ] **Step 2: Run the entire test suite**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: all tests pass — the prior suite (90 tests) plus the new `AppPathsHistoryTests`, `RevisionStoreTests`, `AuditLogTests`, `HistoryServiceTests`, `ModelServiceHistoryTests`, `RelativeTimeTests`, `RevisionProjectionTests`.

- [ ] **Step 3: Manual end-to-end verification**

Run the app and verify, in order:
1. Masterlist: cover edit + Apply → a new masterlist revision appears; `audit_log.json` at `Masterlist/PFMEA/` gains an "Update Cover Page" entry.
2. Masterlist: edit a process item used by ≥1 model and Apply → masterlist gets a revision; each affected model gets a revision (check `Model Files/json/rev_hist/{name}/`); the masterlist audit entry lists `affectedModels`; the models `audit_log.json` (`Models/PFMEA/`) gains **no** entry for the propagation.
3. Model: create a model → its `rev_001.json` exists and a "Create Model" entry appears in the models audit log.
4. Model: rebuild → a new model revision + "Rebuild Model" audit entry.
5. Model: delete → "Delete Model" audit entry, `rev_hist/{name}/` retained.
6. Revision History windows (Masterlist button + per-model History) list revisions newest-first, the date filters narrow the list, and Compare/Restore are visibly disabled.

- [ ] **Step 4: Final commit (if any manual-fix tweaks were needed)**

```bash
git add -- <only files you changed>
git commit -m "test(history): verify revision history + audit end-to-end"
```

---

## Notes for the implementer

- **Run Tasks 8 and 11 together at the `ModelsTabViewModel` constructor:** apply Task 11 Step 1 before building Task 8 (they share the ctor arity change). Commits stay separate.
- **`ModelService` history dependency is optional (`IHistoryService? history = null`)** purely so the ~9 existing `new ModelService(...)` test fixtures keep compiling; DI always injects the real service, so production always records history.
- **Do not `git add -A`** — `main` carries unrelated WIP. Stage only the files each task lists.
- The audit logs deliberately sit at the `PFMEA` doctype level so they are never enumerated as models or masterlists.
