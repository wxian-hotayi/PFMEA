namespace Pfmea.Services.Common;

public class AppPaths
{
    /// <summary>Section under a customer. Only Masterlist is functional today.</summary>
    public const string MasterlistSection = "Masterlist";
    /// <summary>Section holding curated snapshots built from the Masterlist.</summary>
    public const string ModelsSection = "Models";
    /// <summary>Document type under a section. Only PFMEA is functional today.</summary>
    public const string PfmeaDocType = "PFMEA";

    /// <summary>Subfolder that holds the JSON (and its backups), kept apart from the xlsx deliverables.</summary>
    public const string JsonFolderName = "json";
    /// <summary>Canonical Masterlist JSON file name.</summary>
    public const string PfmeaJsonFileName = "pfmea_masterlist.json";
    /// <summary>Subfolder holding per-document revision snapshots.</summary>
    public const string RevHistFolderName = "rev_hist";
    /// <summary>Structured-JSON audit-log file name (kept at the PFMEA doctype level).</summary>
    public const string AuditLogFileName = "audit_log.json";

    public string RootFolder { get; }

    public AppPaths(string rootFolder)
    {
        RootFolder = rootFolder;
    }

    public string CustomerFolder(string customer) =>
        Path.Combine(RootFolder, customer);

    /// <summary>Folder for a document type, e.g. {customer}/Masterlist/PFMEA.</summary>
    public string DocTypeFolder(string customer, string section, string docType) =>
        Path.Combine(CustomerFolder(customer), section, docType);

    /// <summary>The PFMEA document folder ({customer}/Masterlist/PFMEA) — JSON, backups and xlsx live here.</summary>
    public string PfmeaFolder(string customer) =>
        DocTypeFolder(customer, MasterlistSection, PfmeaDocType);

    /// <summary>Legacy json/ subfolder (pre-v2). Retained only so migration can locate and move old
    /// files up to the PFMEA folder; new paths no longer use it.</summary>
    public string PfmeaJsonFolder(string customer) =>
        Path.Combine(PfmeaFolder(customer), JsonFolderName);

    /// <summary>Masterlist JSON ({customer}/Masterlist/PFMEA/pfmea_masterlist.json) — no json/ layer.</summary>
    public string PfmeaJsonPath(string customer) =>
        Path.Combine(PfmeaFolder(customer), PfmeaJsonFileName);

    public string PfmeaXlsxFolder(string customer) =>
        PfmeaFolder(customer);

    /// <summary>Sentinel file for the cross-user Masterlist edit lock ({customer}/Masterlist/PFMEA/edit.lock).</summary>
    public string MasterlistEditLockPath(string customer) =>
        Path.Combine(PfmeaFolder(customer), "edit.lock");

    /// <summary>Masterlist revision snapshots ({customer}/Masterlist/PFMEA/rev_hist) — no json/ layer.</summary>
    public string MasterlistRevHistFolder(string customer) =>
        Path.Combine(PfmeaFolder(customer), RevHistFolderName);

    /// <summary>Masterlist audit log ({customer}/Masterlist/PFMEA/audit_log.json).</summary>
    public string MasterlistAuditLogPath(string customer) =>
        Path.Combine(PfmeaFolder(customer), AuditLogFileName);

    /// <summary>Legacy flat models folder name (pre-v2). Retained only so migration can find old files.</summary>
    public const string ModelFilesFolderName = "Model Files";
    /// <summary>v2 container holding one self-contained subfolder per model.</summary>
    public const string ModelListFolderName = "Model List";

    /// <summary>The Models PFMEA folder ({customer}/Models/PFMEA).</summary>
    public string ModelsPfmeaFolder(string customer) =>
        DocTypeFolder(customer, ModelsSection, PfmeaDocType);

    /// <summary>Legacy flat models folder ({customer}/Models/PFMEA/Model Files). Migration source only.</summary>
    public string ModelFilesFolder(string customer) =>
        Path.Combine(ModelsPfmeaFolder(customer), ModelFilesFolderName);

    /// <summary>Legacy json/ subfolder under Model Files (pre-v2). Migration source only.</summary>
    public string ModelJsonFolder(string customer) =>
        Path.Combine(ModelFilesFolder(customer), JsonFolderName);

    /// <summary>Container of per-model folders ({customer}/Models/PFMEA/Model List).</summary>
    public string ModelListFolder(string customer) =>
        Path.Combine(ModelsPfmeaFolder(customer), ModelListFolderName);

    /// <summary>A model's own self-contained folder ({customer}/Models/PFMEA/Model List/{name}).</summary>
    public string ModelFolder(string customer, string modelName) =>
        Path.Combine(ModelListFolder(customer), modelName);

    public string ModelJsonPath(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), modelName + ".json");

    public string ModelXlsxPath(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), modelName + ".xlsx");

    /// <summary>Per-model cross-user edit lock ({customer}/.../Model List/{name}/{name}.editlock).</summary>
    public string ModelEditLockPath(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), modelName + ".editlock");

    /// <summary>A model's revision snapshots ({customer}/.../Model List/{name}/rev_hist).</summary>
    public string ModelRevHistFolder(string customer, string modelName) =>
        Path.Combine(ModelFolder(customer, modelName), RevHistFolderName);

    /// <summary>Shared models audit log ({customer}/Models/PFMEA/audit_log.json). Lives at the doctype
    /// level so it is never picked up by the per-model folder enumeration.</summary>
    public string ModelsAuditLogPath(string customer) =>
        Path.Combine(ModelsPfmeaFolder(customer), AuditLogFileName);

    public string? FindLinkedXlsx(string customer)
    {
        var folder = PfmeaXlsxFolder(customer);
        if (!Directory.Exists(folder)) return null;
        var files = Directory.EnumerateFiles(folder, "*.xlsx", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).StartsWith("~$"))
            .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
            .ToList();
        return files.FirstOrDefault();
    }

    public string ResolveXlsx(string customer, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return string.Empty;
        return Path.Combine(CustomerFolder(customer), relativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    public static string Relativize(string customerFolder, string fullPath)
    {
        var rel = Path.GetRelativePath(customerFolder, fullPath);
        return rel.Replace(Path.DirectorySeparatorChar, '/');
    }
}
