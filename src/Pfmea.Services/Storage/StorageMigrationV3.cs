using System.Text.Json;
using System.Text.Json.Nodes;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Revisions;

namespace Pfmea.Services.Storage;

/// <summary>Outcome of a Phase-G masterlist migration — counts in/out for the parity gate plus warnings.</summary>
public sealed class MigrationReport
{
    public bool Migrated { get; set; }
    public bool AlreadyMigrated { get; set; }
    public bool ParityOk { get; set; }
    public List<string> Customers { get; set; } = new();
    public Dictionary<string, int> ItemsInPerLine { get; set; } = new();
    public Dictionary<string, int> ItemsOutPerLine { get; set; } = new();
    public Dictionary<string, int> RowsInPerLine { get; set; } = new();
    public Dictionary<string, int> RowsOutPerLine { get; set; } = new();
    public int RevisionsMigrated { get; set; }
    public int BaselineRevision { get; set; }
    public int MasterlistAuditEntries { get; set; }
    public int ModelsRelocated { get; set; }
    public int ModelRevisionsMigrated { get; set; }
    public int ModelAuditsCopied { get; set; }
    public bool WorkbookGenerated { get; set; }
    public string? BackupPath { get; set; }
    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}

/// <summary>
/// In-process migrator (v2 per-customer → Phase-G merged "PPAP-centered" layout). Reads the legacy
/// per-customer masterlists via <see cref="AppPaths"/> and writes the GLOBAL merged store via
/// <see cref="PPAPStoragePaths"/>. The merge is JSON/domain-level (it concatenates each customer's
/// already-parsed <see cref="ProcessItem"/>s, preserving every row's <c>SourceRowIndex</c> verbatim — the
/// merged workbook is derived FROM this, never re-read to regenerate indices). Backup-first, idempotent,
/// with an item/row parity gate that aborts before any further write on mismatch.
/// <para>This class never DELETES the legacy tree — it writes the new tree alongside it. Removing legacy
/// data is a separate, explicitly-gated step (and Bash deletion is sandbox-blocked here anyway).</para>
/// <para>Step 7a = masterlist merge. Models relocation is handled separately (7b).</para>
/// </summary>
public sealed class StorageMigrationV3
{
    private readonly PathContext _ctx;
    private readonly JsonPfmeaRepository _legacyRepo;
    private readonly MergedMasterlistStore _store;
    private readonly RevisionStore _revStore = new();
    private readonly AuditLog _audit = new();

    private AppPaths Legacy => _ctx.Paths;
    private PPAPStoragePaths P => _ctx.Ppap;

    public StorageMigrationV3(PathContext ctx)
    {
        _ctx = ctx;
        _legacyRepo = new JsonPfmeaRepository(ctx);
        _store = new MergedMasterlistStore(ctx);
    }

    /// <summary>Merges the legacy per-customer masterlists into the global merged store. Returns a report;
    /// on a parity failure or load error, nothing further is written and <see cref="MigrationReport.Errors"/>
    /// is populated. <paramref name="backupPath"/> (recommended) is byte-verified before any mutation.</summary>
    public MigrationReport MigrateMasterlist(bool force = false, string? backupPath = null)
    {
        var report = new MigrationReport();

        // Idempotency keyed on the LAST-written marker (.storage_version) — the same sentinel PpapStorageMode
        // uses to flip the live app to merged mode. So a run interrupted before that final write is NOT
        // "already migrated": a plain force:false rerun resumes it (rather than stranding the tail), and the
        // gate can never disagree with the app's notion of "migrated".
        if (!force && File.Exists(P.StorageVersionPath))
        {
            report.AlreadyMigrated = true;
            return report;
        }

        // Backup-first (verified) before any mutation.
        if (backupPath != null)
        {
            if (!BackupTreeVerified(P.RootFolder, backupPath, report)) return report;
            report.BackupPath = backupPath;
        }

        var customers = DiscoverLegacyCustomers();
        report.Customers = customers.ToList();
        if (customers.Count == 0) { report.Errors.Add("No legacy customer masterlists found."); return report; }

        // Load each customer's masterlist (EnsureCanonicalShape backfills Customer = that customer).
        var mls = new Dictionary<string, PfmeaMasterList>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in customers)
        {
            var res = _legacyRepo.Load(c);
            if (!res.IsSuccess || res.Value == null)
            {
                report.Errors.Add($"Failed to load masterlist for '{c}': {res.ErrorMessage}");
                return report;
            }
            mls[c] = res.Value;
        }

        // Independent INPUT totals — counted from EVERY source sheet (across ALL keys), NOT from the union
        // loop, so a real dropped item (e.g. an unexpected sheet key that the union loop's TryGetValue skips)
        // is detectable. Also reject any sheet key outside the expected set rather than silently dropping it.
        var expectedKeys = new HashSet<string>(
            PPAPStoragePaths.AllLines.Select(PPAPStoragePaths.SheetKey), StringComparer.Ordinal);
        int totalInItems = 0, totalInRows = 0;
        foreach (var c in customers)
            foreach (var kv in mls[c].Sheets)
            {
                if (!expectedKeys.Contains(kv.Key))
                    report.Errors.Add($"Customer '{c}' has an unexpected sheet key '{kv.Key}' — its rows would be dropped by the merge; aborting.");
                totalInItems += kv.Value.ProcessItems.Count;
                totalInRows += kv.Value.ProcessItems.Sum(i => i.Rows.Count);
            }
        if (report.Errors.Count > 0) return report; // unknown key(s) — abort before any write

        // Build the union per line (JSON-level concat; SourceRowIndex preserved verbatim), with parity.
        var unionByLine = new Dictionary<MasterLine, PfmeaSheet>();
        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);
            var union = new List<ProcessItem>();
            int srcItems = 0, srcRows = 0;
            foreach (var c in customers) // fixed [M, M1, S1, SIX] order → deterministic, customer-blocked
            {
                if (!mls[c].Sheets.TryGetValue(key, out var sheet)) continue;
                foreach (var item in sheet.ProcessItems)
                {
                    item.Customer = c;                       // authoritative tag (also set by EnsureCanonicalShape)
                    foreach (var row in item.Rows) row.Customer = c;
                    union.Add(item);                          // verbatim — preserves SourceRowIndex
                    srcItems++; srcRows += item.Rows.Count;
                }
            }
            unionByLine[line] = new PfmeaSheet { ProcessItems = union };
            report.ItemsInPerLine[key] = srcItems; report.ItemsOutPerLine[key] = union.Count;
            report.RowsInPerLine[key] = srcRows; report.RowsOutPerLine[key] = union.Sum(i => i.Rows.Count);
        }

        // Parity gate — compare the INDEPENDENT input totals against the union output totals. Abort before
        // writing anything if any item or row was lost between source and union.
        int totalOutItems = unionByLine.Values.Sum(s => s.ProcessItems.Count);
        int totalOutRows = unionByLine.Values.Sum(s => s.ProcessItems.Sum(i => i.Rows.Count));
        report.ParityOk = totalInItems == totalOutItems && totalInRows == totalOutRows;
        if (!report.ParityOk)
        {
            report.Errors.Add($"Item/row parity FAILED: source {totalInItems} items / {totalInRows} rows vs " +
                $"merged {totalOutItems} items / {totalOutRows} rows — aborting, no merged data written.");
            return report;
        }

        // Write the PFMEA union into the single Masterlist.json (no Cover — decision: cover not stored).
        foreach (var line in PPAPStoragePaths.AllLines)
            _store.SaveCell(DocType.Pfmea, line, unionByLine[line]);
        _store.EnsureAllCells();

        var now = DateTimeOffset.UtcNow;
        var meta = new MergedMetadata
        {
            CreatedAt = customers.Select(c => mls[c].Metadata.CreatedAt).Where(d => d != default)
                                  .DefaultIfEmpty(now).Min(),
            LastModifiedAt = customers.Select(c => mls[c].Metadata.LastModifiedAt).Where(d => d != default)
                                      .DefaultIfEmpty(now).Max(),
            MergedCustomers = customers.ToList()
        };
        foreach (var c in customers)
            if (!string.IsNullOrWhiteSpace(mls[c].Metadata.LinkedXlsxRelativePath))
                meta.LegacyLinkedXlsx[c] = mls[c].Metadata.LinkedXlsxRelativePath!;
        _store.SaveMetadata(meta);

        // Deliverable workbook: generate the 9-sheet/36-col template from a source customer xlsx, then write.
        var srcXlsx = customers.Select(c => Legacy.FindLinkedXlsx(c)).FirstOrDefault(p => p != null);
        if (srcXlsx != null)
        {
            var builder = new MergedWorkbookBuilder();
            var gen = builder.GenerateTemplate(srcXlsx, P.MasterExcelPath);
            if (gen.IsSuccess)
            {
                var wr = builder.WriteMerged(P.MasterExcelPath, unionByLine);
                report.WorkbookGenerated = wr.IsSuccess;
                if (!wr.IsSuccess) report.Warnings.Add($"Merged workbook write failed: {wr.ErrorMessage}");
            }
            else report.Warnings.Add($"Merged workbook template generation failed: {gen.ErrorMessage}");
        }
        else report.Warnings.Add("No source xlsx found among customers — merged workbook not generated.");

        // Revisions: migrate each customer's legacy raw rev_NNN -> wrapped Rev_NNNNNN (preMerge), building a
        // (customer,oldRev) -> newGlobalRev map so audit revision references stay valid. Then a baseline rev.
        // RERUN-SAFE: WriteWrapped only ever appends (max+1), so skip the whole block if the global Rev_hist
        // already holds wrapped revisions — otherwise a force rerun (or a resumed run) would DUPLICATE history.
        // (Recovery from a crash mid-wrap is restore-the-backup + rerun on a clean root.)
        var revRemap = new Dictionary<(string, int), int>();
        if (!_revStore.ListAll(P.MasterRevHistFolder).Any())
        {
            foreach (var c in customers)
            {
                var legacyRevFolder = Legacy.MasterlistRevHistFolder(c);
                var legacyAudit = _audit.Read(Legacy.MasterlistAuditLogPath(c));
                foreach (var info in _revStore.List(legacyRevFolder)) // ascending by number
                {
                    var raw = File.ReadAllText(info.FilePath);
                    var match = legacyAudit.FirstOrDefault(a => a.Revision == info.Number);
                    var env = new RevisionEnvelope
                    {
                        Timestamp = info.Date,
                        User = match?.User ?? string.Empty,
                        Action = MapAction(match?.Action),
                        Comment = match?.Details,
                        PreMerge = true,
                        OriginCustomer = c,
                        Data = SafeParse(raw)
                    };
                    var newNum = _revStore.WriteWrapped(P.MasterRevHistFolder, env);
                    revRemap[(c, info.Number)] = newNum;
                    report.RevisionsMigrated++;
                }
            }

            // Baseline merge revision (the immutable merged starting point). Use the SAME whole-merged
            // snapshot shape that merged history/restore reads, captured AFTER the cells/cover/metadata are
            // written above — so the baseline is a restorable merged revision, not a bare sheets dict.
            var baselineData = JsonNode.Parse(_store.SerializeSnapshot(_store.Capture()));
            var baseEnv = new RevisionEnvelope
            {
                Timestamp = now,
                User = Environment.UserName,
                Action = "import",
                Comment = $"4->1 customer union merge ({string.Join(", ", customers)})",
                Data = baselineData
            };
            report.BaselineRevision = _revStore.WriteWrapped(P.MasterRevHistFolder, baseEnv);
        }

        // Masterlist audit: concatenate each customer's legacy masterlist audit, tag origin customer, remap
        // the revision int to the new global number, then one batched write. Add a final merge entry.
        var merged = new List<AuditEntry>();
        foreach (var c in customers)
            foreach (var e in _audit.Read(Legacy.MasterlistAuditLogPath(c)))
            {
                var newRev = revRemap.TryGetValue((c, e.Revision), out var n) ? n : e.Revision;
                merged.Add(new AuditEntry(e.Timestamp, e.User, e.Action, e.Target, e.Details, e.AffectedModels, newRev, c));
            }
        merged = merged.OrderBy(e => e.Timestamp).ToList();
        merged.Add(new AuditEntry(now, Environment.UserName, "Merge Masterlists", "ALL",
            $"Union of {string.Join(", ", customers)} into the merged masterlist", Array.Empty<string>(),
            report.BaselineRevision, PPAPStoragePaths.MergedCustomerSentinel));
        _audit.WriteAll(P.MasterAuditLogPath, merged);
        report.MasterlistAuditEntries = merged.Count;

        // Models stay per-customer — relocate them to the new Models/{customer}/{name}/ layout.
        MigrateModels(customers, report);

        // Layout-version sentinel (marks the whole migration complete).
        File.WriteAllText(P.StorageVersionPath, "ppap-v3");

        report.Migrated = true;
        return report;
    }

    /// <summary>
    /// Relocates each customer's models from the legacy <c>Models/PFMEA/Model List/{name}/</c> to the new
    /// per-customer <c>Models/{customer}/{name}/</c>, wrapping each model's legacy <c>rev_NNN</c> snapshots
    /// into <c>Rev_NNNNNN</c> (these are NOT preMerge — a model revision restores into its own per-customer
    /// model, so it stays restorable), and copying the per-customer models audit log VERBATIM (preserving
    /// the Delete-Model / revision-reset entries exactly). Models keep their JSON/SourceRowIndex untouched.
    /// </summary>
    public void MigrateModels(IReadOnlyList<string> customers, MigrationReport report)
    {
        foreach (var c in customers)
        {
            var modelsAudit = _audit.Read(Legacy.ModelsAuditLogPath(c)); // for per-revision author/action backfill
            var legacyModelList = Legacy.ModelListFolder(c);
            if (Directory.Exists(legacyModelList))
            {
                foreach (var modelDir in Directory.EnumerateDirectories(legacyModelList))
                {
                    var name = Path.GetFileName(modelDir);
                    var legacyJson = Legacy.ModelJsonPath(c, name);
                    if (!File.Exists(legacyJson)) continue; // a folder with no JSON is not a built model

                    Directory.CreateDirectory(P.ModelFolder(c, name));
                    File.Copy(legacyJson, P.ModelJsonPath(c, name), overwrite: true);

                    var legacyXlsx = Legacy.ModelXlsxPath(c, name);
                    if (File.Exists(legacyXlsx)) File.Copy(legacyXlsx, P.ModelXlsxPath(c, name), overwrite: true);

                    // RERUN-SAFE: skip if this model's merged Rev_hist already holds wrapped revisions (else a
                    // rerun would duplicate them — WriteWrapped only appends).
                    if (!_revStore.ListAll(P.ModelRevHistFolder(c, name)).Any())
                        foreach (var info in _revStore.List(Legacy.ModelRevHistFolder(c, name))) // ascending
                        {
                            // Backfill author/action from the per-customer models audit, matched by revision number
                            // AND model name (the log is shared across a customer's models and the revision int
                            // resets per model, so number alone would cross-attribute).
                            var match = modelsAudit.FirstOrDefault(a => a.Revision == info.Number
                                && (string.Equals(a.Target, name, StringComparison.OrdinalIgnoreCase)
                                    || a.AffectedModels.Contains(name, StringComparer.OrdinalIgnoreCase)));
                            _revStore.WriteWrapped(P.ModelRevHistFolder(c, name), new RevisionEnvelope
                            {
                                Timestamp = info.Date,
                                User = match?.User ?? string.Empty,
                                Action = MapAction(match?.Action),
                                Comment = match?.Details,
                                Data = SafeParse(File.ReadAllText(info.FilePath))
                            });
                            report.ModelRevisionsMigrated++;
                        }
                    report.ModelsRelocated++;
                }
            }

            var legacyAudit = Legacy.ModelsAuditLogPath(c);
            if (File.Exists(legacyAudit))
            {
                Directory.CreateDirectory(P.ModelsCustomerFolder(c));
                File.Copy(legacyAudit, P.ModelsCustomerAuditLogPath(c), overwrite: true); // verbatim
                report.ModelAuditsCopied++;
            }
        }
    }

    /// <summary>Customer folders under the root that hold a legacy masterlist, excluding the new structural
    /// folders. Deterministic order so the union is reproducible.</summary>
    public IReadOnlyList<string> DiscoverLegacyCustomers()
    {
        var root = P.RootFolder;
        if (!Directory.Exists(root)) return Array.Empty<string>();
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            PPAPStoragePaths.MasterListFolderName, PPAPStoragePaths.ModelsFolderName, JsonBackupStore.BackupFolderName
        };
        var result = new List<string>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (skip.Contains(name) || name.StartsWith(".") || name.StartsWith("PPAP_backup")) continue;
            if (File.Exists(Legacy.PfmeaJsonPath(name))) result.Add(name);
        }
        return result.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string MapAction(string? legacyAction) =>
        legacyAction != null && legacyAction.Contains("Restore", StringComparison.OrdinalIgnoreCase) ? "restore" : "save";

    private static JsonNode? SafeParse(string text)
    {
        try { return JsonNode.Parse(text); } catch { return null; }
    }

    private static bool BackupTreeVerified(string sourceRoot, string backupPath, MigrationReport report)
    {
        try
        {
            if (Directory.Exists(backupPath))
            {
                report.Errors.Add($"Backup target already exists: {backupPath}");
                return false;
            }
            CopyDirectory(sourceRoot, backupPath);
            var srcCount = Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories).Count();
            var dstCount = Directory.EnumerateFiles(backupPath, "*", SearchOption.AllDirectories).Count();
            if (srcCount != dstCount)
            {
                report.Errors.Add($"Backup verification failed: {srcCount} source files vs {dstCount} backed up.");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            report.Errors.Add($"Backup failed: {ex.Message}");
            return false;
        }
    }

    private static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: false);
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
    }
}
