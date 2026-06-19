using System.Text.Json;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

/// <summary>Metadata block carried inside the single masterlist file. Preserves each source customer's
/// original workbook link under <see cref="LegacyLinkedXlsx"/>, and records which customers are present
/// (<see cref="MergedCustomers"/>).</summary>
public sealed class MergedMetadata
{
    public string SchemaVersion { get; set; } = "2.0";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastModifiedAt { get; set; }
    public DateTimeOffset? LastSyncedAt { get; set; }
    public string? LastSyncDirection { get; set; }
    public string LinkedXlsxRelativePath { get; set; } =
        PPAPStoragePaths.MasterExcelFolderName + "/" + PPAPStoragePaths.MasterExcelFileName;
    public Dictionary<string, string> LegacyLinkedXlsx { get; set; } = new();
    public List<string> MergedCustomers { get; set; } = new();
}

/// <summary>
/// The SINGLE-FILE representation of the merged masterlist — the entire on-disk content of
/// <c>Master_list/Master_json/Masterlist.json</c> AND the <c>data</c> payload of a merged revision.
/// One object holds every doctype/line: PFMEA (functional), CP (data-preserved), PF (placeholder), plus
/// metadata. Cover is intentionally NOT stored (decision). Restoring it reverts the WHOLE masterlist.
/// </summary>
public sealed class MergedMasterlistSnapshot
{
    public string Schema { get; set; } = "ppap-masterlist-single-file/1.0";
    public Dictionary<string, PfmeaSheet> Pfmea { get; set; } = new(); // keyed SMT/BE/Shipping
    public Dictionary<string, CpSheet> Cp { get; set; } = new();
    public Dictionary<string, CpSheet> Pf { get; set; } = new();
    public MergedMetadata Metadata { get; set; } = new();
}

/// <summary>
/// Read/write access to the merged masterlist, stored as ONE file: <c>Master_list/Master_json/Masterlist.json</c>
/// (decision: a single JSON holds all data — no per-(docType,line) cell files, no Cover.json). The masterlist is
/// GLOBAL (no customer segment); PFMEA rows carry a Customer tag. <see cref="LoadForCustomer"/> returns a
/// per-customer <see cref="PfmeaMasterList"/> projection so the rest of the app/model code keeps working on a
/// single-customer masterlist as before. Writes are atomic via <see cref="JsonBackupStore"/>.
/// </summary>
public sealed class MergedMasterlistStore
{
    private readonly PathContext _pathContext;
    private PPAPStoragePaths P => _pathContext.Ppap;

    public MergedMasterlistStore(PathContext pathContext) => _pathContext = pathContext;

    // ---- whole-file I/O ----

    /// <summary>Loads the single Masterlist.json (a missing file reads as empty).</summary>
    private MergedMasterlistSnapshot LoadFile()
    {
        var path = P.MasterlistJsonPath;
        if (!File.Exists(path)) return new MergedMasterlistSnapshot();
        return JsonSerializer.Deserialize<MergedMasterlistSnapshot>(File.ReadAllText(path), PfmeaJson.Options)
               ?? new MergedMasterlistSnapshot();
    }

    private void SaveFile(MergedMasterlistSnapshot file) =>
        JsonBackupStore.WriteAtomic(P.MasterlistJsonPath, JsonSerializer.Serialize(file, PfmeaJson.Options));

    /// <summary>Writes the whole masterlist file in one atomic pass (used by the ingester/migrator).</summary>
    public void SaveWhole(MergedMasterlistSnapshot file) => SaveFile(file);

    /// <summary>True once the single masterlist file exists.</summary>
    public bool Exists() => File.Exists(P.MasterlistJsonPath);

    /// <summary>Creates the single masterlist file (with empty SMT/BE/Shipping sheets for every doctype) if it
    /// doesn't yet exist. Existing content is left untouched. (Name kept for callers; there are no longer 9 cells.)</summary>
    public void EnsureAllCells()
    {
        if (File.Exists(P.MasterlistJsonPath)) return;
        var f = new MergedMasterlistSnapshot();
        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);
            f.Pfmea[key] = new PfmeaSheet();
            f.Cp[key] = new CpSheet();
            f.Pf[key] = new CpSheet();
        }
        SaveFile(f);
    }

    // ---- PFMEA sections (the functional doctype) ----

    /// <summary>Loads one PFMEA line section as a <see cref="PfmeaSheet"/>; CP/PF return empty here (use the
    /// Cp accessors). A missing file/section reads as empty.</summary>
    public PfmeaSheet LoadCell(DocType docType, MasterLine line)
    {
        if (docType != DocType.Pfmea) return new PfmeaSheet();
        return LoadFile().Pfmea.TryGetValue(PPAPStoragePaths.SheetKey(line), out var s) ? s : new PfmeaSheet();
    }

    /// <summary>Writes one PFMEA line section back into the single file (read-modify-write, atomic).</summary>
    public void SaveCell(DocType docType, MasterLine line, PfmeaSheet sheet)
    {
        if (docType != DocType.Pfmea) return;
        var f = LoadFile();
        f.Pfmea[PPAPStoragePaths.SheetKey(line)] = sheet;
        SaveFile(f);
    }

    // ---- CP / PF sections (data-preserved / placeholder) ----

    public CpSheet LoadCpCell(DocType docType, MasterLine line)
    {
        var f = LoadFile();
        var dict = docType == DocType.Pf ? f.Pf : f.Cp;
        return dict.TryGetValue(PPAPStoragePaths.SheetKey(line), out var s) ? s : new CpSheet();
    }

    public void SaveCpCell(DocType docType, MasterLine line, CpSheet sheet)
    {
        var f = LoadFile();
        var key = PPAPStoragePaths.SheetKey(line);
        if (docType == DocType.Pf) f.Pf[key] = sheet; else f.Cp[key] = sheet;
        SaveFile(f);
    }

    // ---- metadata (lives inside the file) ----

    public MergedMetadata LoadMetadata() => LoadFile().Metadata;

    public void SaveMetadata(MergedMetadata metadata)
    {
        var f = LoadFile();
        f.Metadata = metadata;
        SaveFile(f);
    }

    // ---- customer discovery ----

    /// <summary>Distinct Customer tags across the PFMEA sections, case-insensitive order.</summary>
    public IReadOnlyList<string> Customers()
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in LoadFile().Pfmea.Values)
            foreach (var item in sheet.ProcessItems)
                if (!string.IsNullOrWhiteSpace(item.Customer))
                    set.Add(item.Customer);
        return set.ToList();
    }

    // ---- per-customer projection ----

    /// <summary>Projects the merged file down to ONE customer (its tagged PFMEA items). Cover is not stored, so
    /// the projection's Cover is null. Fresh from disk each call.</summary>
    public PfmeaMasterList LoadForCustomer(string customer)
    {
        var f = LoadFile();
        var ml = new PfmeaMasterList { Customer = customer };
        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);
            var items = (f.Pfmea.TryGetValue(key, out var sheet) ? sheet.ProcessItems : new List<ProcessItem>())
                .Where(pi => string.Equals(pi.Customer, customer, StringComparison.OrdinalIgnoreCase))
                .ToList();
            ml.Sheets[key] = new PfmeaSheet { ProcessItems = items };
        }
        ml.Cover = null;
        ml.Metadata = ToMetadata(f.Metadata);
        PfmeaJson.EnsureCanonicalShape(ml, customer);
        return ml;
    }

    /// <summary>Writes one customer's edited masterlist back INTO the single file: for each PFMEA line it replaces
    /// exactly that customer's tagged items (other customers untouched). Re-stamps the Customer tag defensively.</summary>
    public void SaveCustomerProjection(string customer, PfmeaMasterList projection)
    {
        if (string.IsNullOrWhiteSpace(customer) || PPAPStoragePaths.IsMergedSentinel(customer))
            throw new ArgumentException(
                $"Cannot write back the merged masterlist for the non-customer value '{customer}'. " +
                "Select a specific customer to edit.", nameof(customer));

        var f = LoadFile();
        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);
            if (!f.Pfmea.TryGetValue(key, out var sheet)) f.Pfmea[key] = sheet = new PfmeaSheet();

            sheet.ProcessItems.RemoveAll(pi => string.Equals(pi.Customer, customer, StringComparison.OrdinalIgnoreCase));

            if (projection.Sheets.TryGetValue(key, out var src))
                foreach (var item in src.ProcessItems)
                {
                    item.Customer = customer;
                    foreach (var row in item.Rows) row.Customer = customer;
                    sheet.ProcessItems.Add(item);
                }
        }
        f.Metadata.LastModifiedAt = DateTimeOffset.UtcNow;
        SaveFile(f);
    }

    /// <summary>Loads the FULL merged masterlist (ALL customers, Customer tags retained) for the READ-ONLY
    /// "All customers" view. Customer is the merged sentinel (not saveable); Cover null (not stored).</summary>
    public PfmeaMasterList LoadAll()
    {
        var f = LoadFile();
        var ml = new PfmeaMasterList { Customer = PPAPStoragePaths.MergedCustomerSentinel, Cover = null };
        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);
            ml.Sheets[key] = f.Pfmea.TryGetValue(key, out var sheet) ? sheet : new PfmeaSheet();
        }
        ml.Metadata = ToMetadata(f.Metadata);
        return ml;
    }

    // ---- whole-merged snapshot / restore (merged masterlist revision data) ----

    /// <summary>Captures the full merged masterlist (the single-file content) for a revision.</summary>
    public MergedMasterlistSnapshot Capture() => LoadFile();

    public string SerializeSnapshot(MergedMasterlistSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, PfmeaJson.Options);

    public MergedMasterlistSnapshot? DeserializeSnapshot(string json) =>
        JsonSerializer.Deserialize<MergedMasterlistSnapshot>(json, PfmeaJson.Options);

    /// <summary>Projects a captured snapshot down to ONE customer (same shape as <see cref="LoadForCustomer"/>).</summary>
    public PfmeaMasterList ProjectSnapshot(MergedMasterlistSnapshot snapshot, string customer)
    {
        var ml = new PfmeaMasterList { Customer = customer };
        foreach (var line in PPAPStoragePaths.AllLines)
        {
            var key = PPAPStoragePaths.SheetKey(line);
            var items = (snapshot.Pfmea.TryGetValue(key, out var sheet) ? sheet.ProcessItems : new List<ProcessItem>())
                .Where(pi => string.Equals(pi.Customer, customer, StringComparison.OrdinalIgnoreCase))
                .ToList();
            ml.Sheets[key] = new PfmeaSheet { ProcessItems = items };
        }
        ml.Cover = null;
        PfmeaJson.EnsureCanonicalShape(ml, customer);
        return ml;
    }

    /// <summary>Reverts the WHOLE merged masterlist to a captured snapshot (writes the whole single file).</summary>
    public void Restore(MergedMasterlistSnapshot snapshot) => SaveFile(snapshot);

    private static PfmeaMetadata ToMetadata(MergedMetadata meta) => new()
    {
        CreatedAt = meta.CreatedAt,
        LastModifiedAt = meta.LastModifiedAt,
        LastSyncedAt = meta.LastSyncedAt,
        LastSyncDirection = meta.LastSyncDirection,
        LinkedXlsxRelativePath = meta.LinkedXlsxRelativePath
    };
}
