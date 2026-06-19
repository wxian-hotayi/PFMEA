using System.Text.Json;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Storage;

public sealed class JsonPfmeaRepository : IPfmeaRepository
{
    private readonly PathContext _pathContext;
    private AppPaths Paths => _pathContext.Paths;

    public JsonPfmeaRepository(PathContext pathContext)
    {
        _pathContext = pathContext;
    }

    public bool Exists(string customer)
    {
        MigrateLayoutIfNeeded(customer);
        return File.Exists(Paths.PfmeaJsonPath(customer));
    }

    public Result<PfmeaMasterList> Load(string customer)
    {
        MigrateLayoutIfNeeded(customer);
        var path = Paths.PfmeaJsonPath(customer);
        if (!File.Exists(path))
            return Result<PfmeaMasterList>.Fail(ErrorCode.JsonNotFound, $"JSON not found for customer {customer}");

        try
        {
            var json = File.ReadAllText(path);
            var masterList = JsonSerializer.Deserialize<PfmeaMasterList>(json, PfmeaJson.Options);
            if (masterList == null)
                return Result<PfmeaMasterList>.Fail(ErrorCode.JsonMalformed, "Deserialized to null");
            PfmeaJson.EnsureCanonicalShape(masterList, customer);
            return Result<PfmeaMasterList>.Ok(masterList);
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

    public Result Save(PfmeaMasterList masterList)
    {
        var customer = masterList.Customer;
        if (string.IsNullOrWhiteSpace(customer))
            return Result.Fail(ErrorCode.WriteFailed, "Customer is empty");

        var path = Paths.PfmeaJsonPath(customer);

        try
        {
            masterList.Metadata.LastModifiedAt = DateTimeOffset.UtcNow;
            var json = JsonSerializer.Serialize(masterList, PfmeaJson.Options);
            JsonBackupStore.WriteAtomic(path, json);
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return Result.Fail(ErrorCode.WriteFailed, ex.Message);
        }
    }

    public Result<PfmeaMasterList> CreateEmpty(string customer)
    {
        var linkedXlsx = Paths.FindLinkedXlsx(customer);
        string? linkedRelative = null;
        if (linkedXlsx != null)
        {
            linkedRelative = AppPaths.Relativize(Paths.CustomerFolder(customer), linkedXlsx);
        }

        var masterList = PfmeaMasterList.CreateEmpty(customer, linkedRelative);
        var saveResult = Save(masterList);
        if (!saveResult.IsSuccess)
            return Result<PfmeaMasterList>.Fail(saveResult.ErrorCode, saveResult.ErrorMessage ?? "Save failed");
        return Result<PfmeaMasterList>.Ok(masterList);
    }

    /// <summary>
    /// One-time, idempotent migration to the v2 flat layout: moves the Masterlist JSON and the
    /// rev_hist/ folder OUT of the legacy json/ subfolder up to the PFMEA folder, then removes the empty
    /// json/. (A pre-v1 customer whose JSON is already flat needs no move.) Also cleans up any leftover
    /// backup/ folders. Best-effort — anything locked is retried on the next access.
    /// </summary>
    private void MigrateLayoutIfNeeded(string customer)
    {
        var jsonFolder = Paths.PfmeaJsonFolder(customer); // legacy json/ subfolder

        JsonBackupStore.RemoveLegacyBackupFolder(Paths.PfmeaFolder(customer));
        JsonBackupStore.RemoveLegacyBackupFolder(jsonFolder);

        // Move json/pfmea_masterlist.json up to the PFMEA folder.
        var newJson = Paths.PfmeaJsonPath(customer); // now flat
        var oldJson = Path.Combine(jsonFolder, AppPaths.PfmeaJsonFileName);
        if (!File.Exists(newJson) && File.Exists(oldJson))
        {
            try { File.Move(oldJson, newJson); } catch { /* retry next access */ }
        }

        // Move json/rev_hist/ up to PFMEA/rev_hist/.
        var oldRev = Path.Combine(jsonFolder, AppPaths.RevHistFolderName);
        var newRev = Paths.MasterlistRevHistFolder(customer); // now flat
        if (Directory.Exists(oldRev) && !Directory.Exists(newRev))
        {
            try { Directory.Move(oldRev, newRev); } catch { /* retry next access */ }
        }

        // Drop the now-empty legacy json/ folder.
        try
        {
            if (Directory.Exists(jsonFolder) && !Directory.EnumerateFileSystemEntries(jsonFolder).Any())
                Directory.Delete(jsonFolder);
        }
        catch { /* leave it if not empty / locked */ }
    }
}
