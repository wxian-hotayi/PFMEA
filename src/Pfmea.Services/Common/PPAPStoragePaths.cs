using System.Collections.Generic;

namespace Pfmea.Services.Common;

/// <summary>Document type in the PPAP storage matrix. Only <see cref="Pfmea"/> is functional today;
/// <see cref="Cp"/>/<see cref="Pf"/> are created as empty placeholders (Phase G decision 2).</summary>
public enum DocType { Pfmea, Cp, Pf }

/// <summary>Production line in the PPAP storage matrix. The on-disk FILENAME token is uppercase
/// (e.g. SHIPPING), but the in-memory / in-JSON sheet dictionary key keeps its canonical casing
/// ("Shipping") — see <see cref="PPAPStoragePaths.SheetKey"/>.</summary>
public enum MasterLine { Smt, Be, Shipping }

/// <summary>
/// Phase G "PPAP-centered" target storage layout. Two roots under the PPAP folder:
/// a SINGLE global <c>Master_list/</c> (the 4 customers' masterlists are merged into one, rows tagged by
/// Customer — so there is NO customer segment here), and per-customer <c>Models/{customer}/{model}/</c>.
/// This class describes ONLY the target layout; legacy (per-customer) paths remain on <see cref="AppPaths"/>
/// so the in-process migrator can read old files while writing new ones.
/// </summary>
public sealed class PPAPStoragePaths
{
    // ---- folder / file names (no hardcoded literals elsewhere) ----
    public const string MasterListFolderName = "Master_list";
    public const string MasterExcelFolderName = "Master_excel";
    public const string MasterJsonFolderName = "Master_json";
    public const string ModelsFolderName = "Models";
    public const string RevHistFolderName = "Rev_hist";
    public const string AuditLogFileName = "audit_log.json";
    public const string MasterExcelFileName = "Master_list.xlsx";
    /// <summary>The SINGLE merged-masterlist JSON file (decision: one file holds all data — PFMEA/CP/PF + metadata).</summary>
    public const string MasterlistJsonFileName = "Masterlist.json";
    public const string CoverJsonFileName = "Cover.json";
    public const string MetadataJsonFileName = "Metadata.json";
    public const string EditLockFileName = "edit.lock";
    public const string ModelEditLockExtension = ".editlock";
    public const string RevisionFilePrefix = "Rev_";
    public const string RevisionFileExtension = ".json";
    public const string RevisionNumberFormat = "000000"; // 6-digit, e.g. Rev_000001.json

    /// <summary>Layout-version sentinel file at the PPAP root; its presence marks a migrated tree.</summary>
    public const string StorageVersionFileName = ".storage_version";

    /// <summary>Value used for <c>PfmeaMasterList.Customer</c> in the merged Master_json files (the union
    /// spans every customer). Intentionally NOT a real customer and illegal as a path segment, so any code
    /// that still routed a save by document customer fails loudly instead of mis-filing the merged store.</summary>
    public const string MergedCustomerSentinel = "MERGED";

    /// <summary>All document types in storage order.</summary>
    public static readonly IReadOnlyList<DocType> AllDocTypes = new[] { DocType.Pfmea, DocType.Cp, DocType.Pf };
    /// <summary>All lines in storage order.</summary>
    public static readonly IReadOnlyList<MasterLine> AllLines = new[] { MasterLine.Smt, MasterLine.Be, MasterLine.Shipping };

    public string RootFolder { get; }

    public PPAPStoragePaths(string rootFolder) => RootFolder = rootFolder;

    // ---- Master list (GLOBAL; no customer segment) ----
    public string MasterListRoot => Path.Combine(RootFolder, MasterListFolderName);
    public string MasterExcelFolder => Path.Combine(MasterListRoot, MasterExcelFolderName);
    public string MasterExcelPath => Path.Combine(MasterExcelFolder, MasterExcelFileName);
    public string MasterJsonFolder => Path.Combine(MasterListRoot, MasterJsonFolderName);

    /// <summary>The single merged-masterlist JSON: Master_json/Masterlist.json (all data in one file).</summary>
    public string MasterlistJsonPath => Path.Combine(MasterJsonFolder, MasterlistJsonFileName);

    /// <summary>Legacy per-(docType,line) cell path, e.g. Master_json/PFMEA_SHIPPING.json. Retained for the
    /// migrator's compatibility only; the live store now uses the single <see cref="MasterlistJsonPath"/>.</summary>
    public string MasterJsonPath(DocType docType, MasterLine line) =>
        Path.Combine(MasterJsonFolder, $"{FileToken(docType)}_{FileToken(line)}{RevisionFileExtension}");

    public string CoverJsonPath => Path.Combine(MasterJsonFolder, CoverJsonFileName);
    public string MetadataJsonPath => Path.Combine(MasterJsonFolder, MetadataJsonFileName);
    public string MasterRevHistFolder => Path.Combine(MasterListRoot, RevHistFolderName);
    public string MasterRevisionPath(int number) => Path.Combine(MasterRevHistFolder, RevisionFileName(number));
    public string MasterAuditLogPath => Path.Combine(MasterListRoot, AuditLogFileName);

    /// <summary>Global masterlist edit lock (whole merged document).</summary>
    public string MasterEditLockPath => Path.Combine(MasterListRoot, EditLockFileName);

    /// <summary>Per-customer logical sub-lock over the merged masterlist (Phase G decision: editing one
    /// customer's rows must not block another's). A distinct sentinel file per customer.</summary>
    public string MasterCustomerEditLockPath(string customer) =>
        Path.Combine(MasterListRoot, $"edit.{customer}.lock");

    public string StorageVersionPath => Path.Combine(RootFolder, StorageVersionFileName);

    // ---- Models (PER-CUSTOMER) ----
    public string ModelsRoot => Path.Combine(RootFolder, ModelsFolderName);
    public string ModelsCustomerFolder(string customer) => Path.Combine(ModelsRoot, customer);

    /// <summary>Per-customer models audit log (Models/{customer}/audit_log.json). Lives above the model
    /// folders so a model-folder deletion never removes it (and Delete-Model entries survive).</summary>
    public string ModelsCustomerAuditLogPath(string customer) =>
        Path.Combine(ModelsCustomerFolder(customer), AuditLogFileName);

    public string ModelFolder(string customer, string modelName) =>
        Path.Combine(ModelsCustomerFolder(customer), modelName);

    public string ModelJsonPath(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), modelName + ".json");

    public string ModelXlsxPath(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), modelName + ".xlsx");

    public string ModelEditLockPath(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), modelName + ModelEditLockExtension);

    public string ModelRevHistFolder(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), RevHistFolderName);

    public string ModelRevisionPath(string customer, string modelName, int number) =>
        Path.Combine(ModelRevHistFolder(customer, modelName), RevisionFileName(number));

    // ---- helpers ----

    /// <summary>6-digit wrapped revision file name, e.g. Rev_000001.json.</summary>
    public static string RevisionFileName(int number) =>
        $"{RevisionFilePrefix}{number.ToString(RevisionNumberFormat)}{RevisionFileExtension}";

    /// <summary>Uppercase on-disk filename token for a document type.</summary>
    public static string FileToken(DocType docType) => docType switch
    {
        DocType.Pfmea => "PFMEA",
        DocType.Cp => "CP",
        DocType.Pf => "PF",
        _ => throw new ArgumentOutOfRangeException(nameof(docType))
    };

    /// <summary>Uppercase on-disk filename token for a line (note: SHIPPING, not Shipping).</summary>
    public static string FileToken(MasterLine line) => line switch
    {
        MasterLine.Smt => "SMT",
        MasterLine.Be => "BE",
        MasterLine.Shipping => "SHIPPING",
        _ => throw new ArgumentOutOfRangeException(nameof(line))
    };

    /// <summary>Canonical in-memory / in-JSON sheet dictionary key for a line ("Shipping" keeps its casing
    /// so existing model JSONs and the <c>PfmeaSheets.Keys</c> contract are not disturbed).</summary>
    public static string SheetKey(MasterLine line) => line switch
    {
        MasterLine.Smt => "SMT",
        MasterLine.Be => "BE",
        MasterLine.Shipping => "Shipping",
        _ => throw new ArgumentOutOfRangeException(nameof(line))
    };

    /// <summary>True if the value is the merged-store sentinel (illegal as a real customer / path segment).</summary>
    public static bool IsMergedSentinel(string? customer) =>
        string.Equals(customer, MergedCustomerSentinel, StringComparison.Ordinal);
}
