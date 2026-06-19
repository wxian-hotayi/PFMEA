using System.Text.Json;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

public sealed class ModelRepository : IModelRepository
{
    private readonly PathContext _pathContext;
    private readonly ModelPathResolver _resolver;
    private AppPaths Paths => _pathContext.Paths;

    public ModelRepository(PathContext pathContext)
    {
        _pathContext = pathContext;
        _resolver = new ModelPathResolver(pathContext); // legacy paths in the legacy layout -> behaviour unchanged
    }

    public IReadOnlyList<ModelSummary> List(string customer)
    {
        MigrateLayoutIfNeeded(customer);
        var root = _resolver.ModelsContainer(customer);
        if (!Directory.Exists(root)) return Array.Empty<ModelSummary>();

        var summaries = new List<ModelSummary>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(dir);
            var jsonPath = _resolver.ModelJsonPath(customer, name);
            if (!File.Exists(jsonPath)) continue; // a folder with only an xlsx is an unbuilt import candidate
            try
            {
                var ml = JsonSerializer.Deserialize<PfmeaMasterList>(File.ReadAllText(jsonPath), PfmeaJson.Options);
                if (ml == null) continue;
                var totalRows = ml.Sheets.Values.Sum(s => s.ProcessItems.Sum(p => p.Rows.Count));
                summaries.Add(new ModelSummary(
                    name,
                    ml.Metadata.CreatedAt,
                    ml.Metadata.LastModifiedAt,
                    totalRows));
            }
            catch
            {
                // Skip unreadable/partial files rather than failing the whole listing.
            }
        }

        return summaries
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool Exists(string customer, string modelName)
    {
        MigrateLayoutIfNeeded(customer);
        return File.Exists(_resolver.ModelJsonPath(customer, modelName));
    }

    public Result<PfmeaMasterList> Load(string customer, string modelName)
    {
        MigrateLayoutIfNeeded(customer);
        var path = _resolver.ModelJsonPath(customer, modelName);
        if (!File.Exists(path))
            return Result<PfmeaMasterList>.Fail(ErrorCode.JsonNotFound, $"Model not found: {modelName}");

        try
        {
            var ml = JsonSerializer.Deserialize<PfmeaMasterList>(File.ReadAllText(path), PfmeaJson.Options);
            if (ml == null)
                return Result<PfmeaMasterList>.Fail(ErrorCode.JsonMalformed, "Deserialized to null");
            PfmeaJson.EnsureCanonicalShape(ml, customer);
            return Result<PfmeaMasterList>.Ok(ml);
        }
        catch (JsonException ex)
        {
            return Result<PfmeaMasterList>.Fail(ErrorCode.JsonMalformed, ex.Message);
        }
        catch (Exception ex)
        {
            return Result<PfmeaMasterList>.Fail(ErrorCode.Unknown, ex.Message);
        }
    }

    public Result Save(string customer, string modelName, PfmeaMasterList model)
    {
        if (string.IsNullOrWhiteSpace(modelName))
            return Result.Fail(ErrorCode.WriteFailed, "Model name is empty");

        try
        {
            model.Customer = customer;
            var json = JsonSerializer.Serialize(model, PfmeaJson.Options);
            JsonBackupStore.WriteAtomic(_resolver.ModelJsonPath(customer, modelName), json);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, ex.Message);
        }
    }

    public Result Delete(string customer, string modelName)
    {
        try
        {
            JsonBackupStore.Delete(_resolver.ModelJsonPath(customer, modelName));
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, ex.Message);
        }
    }

    public IReadOnlyList<string> ListUnlinkedXlsx(string customer)
    {
        MigrateLayoutIfNeeded(customer);
        var root = _resolver.ModelsContainer(customer);
        if (!Directory.Exists(root)) return Array.Empty<string>();

        var results = new List<string>();

        // (a) A loose xlsx dropped directly into Model List/ (no enclosing folder yet).
        foreach (var xlsx in Directory.EnumerateFiles(root, "*.xlsx", SearchOption.TopDirectoryOnly))
        {
            if (!Path.GetFileName(xlsx).StartsWith("~$")) results.Add(xlsx);
        }

        // (b) A per-model folder that holds an xlsx but no sibling json (manually created, not yet built).
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (File.Exists(_resolver.ModelJsonPath(customer, name))) continue; // a real, built model
            var xlsx = _resolver.ModelXlsxPath(customer, name);
            if (File.Exists(xlsx) && !Path.GetFileName(xlsx).StartsWith("~$")) results.Add(xlsx);
        }

        return results.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// One-time, idempotent migration to the v2 per-model layout: each model's xlsx (from the legacy
    /// flat "Model Files/" folder), its JSON (from "Model Files/json/"), and its revisions (from
    /// "Model Files/json/rev_hist/{name}/") are moved into a self-contained "Model List/{name}/" folder.
    /// Stale editlocks are dropped. Best-effort — anything locked is retried on the next access.
    /// </summary>
    private void MigrateLayoutIfNeeded(string customer)
    {
        if (_resolver.IsMigrated) return; // the legacy v1->v2 model migration never runs on a merged tree

        var legacyFolder = Paths.ModelFilesFolder(customer); // old "Model Files"
        if (!Directory.Exists(legacyFolder)) return;

        var legacyJsonFolder = Paths.ModelJsonFolder(customer); // old "Model Files/json"
        JsonBackupStore.RemoveLegacyBackupFolder(legacyFolder);
        JsonBackupStore.RemoveLegacyBackupFolder(legacyJsonFolder);

        // Discover model names from both the loose xlsx and the json/ files of the old layout.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var x in Directory.EnumerateFiles(legacyFolder, "*.xlsx", SearchOption.TopDirectoryOnly))
                if (!Path.GetFileName(x).StartsWith("~$")) names.Add(Path.GetFileNameWithoutExtension(x));
        }
        catch { }
        try
        {
            if (Directory.Exists(legacyJsonFolder))
                foreach (var j in Directory.EnumerateFiles(legacyJsonFolder, "*.json", SearchOption.TopDirectoryOnly))
                    names.Add(Path.GetFileNameWithoutExtension(j));
        }
        catch { }

        foreach (var name in names)
        {
            try
            {
                Directory.CreateDirectory(_resolver.ModelFolder(customer, name));

                var oldXlsx = Path.Combine(legacyFolder, name + ".xlsx");
                var newXlsx = _resolver.ModelXlsxPath(customer, name);
                if (File.Exists(oldXlsx) && !File.Exists(newXlsx)) File.Move(oldXlsx, newXlsx);

                var oldJson = Path.Combine(legacyJsonFolder, name + ".json");
                var newJson = _resolver.ModelJsonPath(customer, name);
                if (File.Exists(oldJson) && !File.Exists(newJson)) File.Move(oldJson, newJson);

                var oldRev = Path.Combine(legacyJsonFolder, AppPaths.RevHistFolderName, name);
                var newRev = _resolver.ModelRevHistFolder(customer, name);
                if (Directory.Exists(oldRev) && !Directory.Exists(newRev)) Directory.Move(oldRev, newRev);

                var oldLock = Path.Combine(legacyFolder, name + ".editlock");
                if (File.Exists(oldLock)) { try { File.Delete(oldLock); } catch { } } // stale; not worth moving
            }
            catch { /* retry on next access */ }
        }

        // Best-effort cleanup of the emptied legacy folders.
        TryDeleteIfEmpty(Path.Combine(legacyJsonFolder, AppPaths.RevHistFolderName));
        TryDeleteIfEmpty(legacyJsonFolder);
        TryDeleteIfEmpty(legacyFolder);
    }

    private static void TryDeleteIfEmpty(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch { /* leave non-empty / locked dirs */ }
    }

}
