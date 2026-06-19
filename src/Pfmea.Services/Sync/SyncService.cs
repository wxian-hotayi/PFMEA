using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Storage;

namespace Pfmea.Services.Sync;

public sealed class SyncService : ISyncService
{
    private readonly IPfmeaRepository _repo;
    private readonly IExcelReader _excelReader;
    private readonly IExcelWriter _excelWriter;
    private readonly PathContext _pathContext;
    private AppPaths Paths => _pathContext.Paths;

    public SyncService(
        IPfmeaRepository repo,
        IExcelReader excelReader,
        IExcelWriter excelWriter,
        PathContext pathContext)
    {
        _repo = repo;
        _excelReader = excelReader;
        _excelWriter = excelWriter;
        _pathContext = pathContext;
    }

    public Result<SyncState> CheckState(string customer)
    {
        var reportRes = BuildReport(customer);
        if (!reportRes.IsSuccess)
            return Result<SyncState>.Fail(reportRes.ErrorCode, reportRes.ErrorMessage ?? "Check failed");
        return Result<SyncState>.Ok(reportRes.Value!.State);
    }

    public Result<SyncReport> BuildReport(string customer)
    {
        if (!_repo.Exists(customer))
        {
            return Result<SyncReport>.Ok(new SyncReport(customer, SyncState.NoXlsx, Array.Empty<FileDiff>()));
        }

        var jsonResult = _repo.Load(customer);
        if (!jsonResult.IsSuccess)
            return Result<SyncReport>.Fail(jsonResult.ErrorCode, jsonResult.ErrorMessage ?? "Load failed");
        var jsonMl = jsonResult.Value!;

        var xlsxRel = jsonMl.Metadata.LinkedXlsxRelativePath;
        if (string.IsNullOrWhiteSpace(xlsxRel))
        {
            return Result<SyncReport>.Ok(new SyncReport(customer, SyncState.NoXlsx, Array.Empty<FileDiff>()));
        }

        var xlsxPath = Paths.ResolveXlsx(customer, xlsxRel);
        if (!File.Exists(xlsxPath))
        {
            return Result<SyncReport>.Ok(new SyncReport(customer, SyncState.NoXlsx, Array.Empty<FileDiff>()));
        }

        var excelResult = _excelReader.Read(xlsxPath, customer);
        if (!excelResult.IsSuccess)
            return Result<SyncReport>.Fail(excelResult.ErrorCode, excelResult.ErrorMessage ?? "Read failed");
        var excelMl = excelResult.Value!;

        var mismatches = DiffMasterLists(jsonMl, excelMl);

        var state = jsonMl.IsEmpty()
            ? SyncState.Empty
            : (mismatches.Count == 0 ? SyncState.InSync : SyncState.Drifted);

        var fileDiff = new FileDiff(xlsxRel, mismatches);
        var report = new SyncReport(customer, state, new[] { fileDiff });
        return Result<SyncReport>.Ok(report);
    }

    public Result Apply(string customer, IReadOnlyList<SyncDecision> decisions)
    {
        if (!_repo.Exists(customer))
            return Result.Fail(ErrorCode.JsonNotFound, $"No JSON exists for {customer}");

        var jsonResult = _repo.Load(customer);
        if (!jsonResult.IsSuccess) return jsonResult;
        var jsonMl = jsonResult.Value!;

        foreach (var decision in decisions)
        {
            if (decision.Direction == SyncDirection.Skip) continue;

            var xlsxPath = Paths.ResolveXlsx(customer, decision.XlsxRelativePath);

            if (decision.Direction == SyncDirection.UseExcel)
            {
                if (!File.Exists(xlsxPath))
                    return Result.Fail(ErrorCode.XlsxNotFound, $"xlsx missing: {xlsxPath}");
                var readRes = _excelReader.Read(xlsxPath, customer);
                if (!readRes.IsSuccess) return readRes;
                var fresh = readRes.Value!;

                fresh.Metadata = jsonMl.Metadata;
                fresh.Metadata.LinkedXlsxRelativePath = decision.XlsxRelativePath;
                fresh.Metadata.LastSyncedAt = DateTimeOffset.UtcNow;
                fresh.Metadata.LastSyncDirection = nameof(SyncDirection.UseExcel);

                var saveRes = _repo.Save(fresh);
                if (!saveRes.IsSuccess) return saveRes;
                jsonMl = fresh;
            }
            else if (decision.Direction == SyncDirection.UseJson)
            {
                var writeRes = _excelWriter.Write(jsonMl, xlsxPath);
                if (!writeRes.IsSuccess) return writeRes;

                jsonMl.Metadata.LastSyncedAt = DateTimeOffset.UtcNow;
                jsonMl.Metadata.LastSyncDirection = nameof(SyncDirection.UseJson);
                var saveRes = _repo.Save(jsonMl);
                if (!saveRes.IsSuccess) return saveRes;
            }
        }

        return Result.Ok();
    }

    internal static IReadOnlyList<FieldDiff> DiffMasterLists(PfmeaMasterList json, PfmeaMasterList excel)
    {
        var diffs = new List<FieldDiff>();
        DiffCover(json.Cover, excel.Cover, diffs);
        foreach (var sheetKey in PfmeaSheets.Keys)
        {
            var jsonSheet = json.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();
            var excelSheet = excel.Sheets.GetValueOrDefault(sheetKey) ?? new PfmeaSheet();
            DiffSheets(sheetKey, jsonSheet, excelSheet, diffs);
        }
        return diffs;
    }

    private static void DiffCover(PfmeaCoverInfo? json, PfmeaCoverInfo? excel, List<FieldDiff> diffs)
    {
        var jsonFields = json?.Fields ?? new List<CoverField>();
        var excelFields = excel?.Fields ?? new List<CoverField>();
        var max = Math.Max(jsonFields.Count, excelFields.Count);
        for (int i = 0; i < max; i++)
        {
            var j = i < jsonFields.Count ? jsonFields[i] : null;
            var e = i < excelFields.Count ? excelFields[i] : null;

            if (j == null && e != null)
            {
                diffs.Add(new FieldDiff("Cover", i, null, e.Title, "Title", null, e.Title));
                if (!string.IsNullOrEmpty(e.Value))
                    diffs.Add(new FieldDiff("Cover", i, null, e.Title, "Value", null, e.Value));
                continue;
            }
            if (e == null && j != null)
            {
                diffs.Add(new FieldDiff("Cover", i, null, j.Title, "Title", j.Title, null));
                if (!string.IsNullOrEmpty(j.Value))
                    diffs.Add(new FieldDiff("Cover", i, null, j.Title, "Value", j.Value, null));
                continue;
            }
            if (j == null || e == null) continue;

            if (!ValueNormalizer.AreEquivalent(j.Title, e.Title))
                diffs.Add(new FieldDiff("Cover", i, null, j.Title, "Title", j.Title, e.Title));
            if (!ValueNormalizer.AreEquivalent(j.Value, e.Value))
                diffs.Add(new FieldDiff("Cover", i, null, j.Title, "Value", j.Value, e.Value));
        }
    }

    private static void DiffSheets(string sheetKey, PfmeaSheet json, PfmeaSheet excel, List<FieldDiff> diffs)
    {
        // Match process items by Code first, then diff rows positionally WITHIN each matched item.
        // This localizes drift: inserting, removing or reordering a whole process item no longer
        // shifts the positional pairing of every following item's rows (the old flat-index approach
        // reported the entire tail as drifted after a single insertion). Rows are still paired
        // positionally inside an item, which keeps field-level edits showing as field changes.
        // Duplicate codes (rare/malformed data) are paired in order of appearance.
        var excelByCode = new Dictionary<string, Queue<ProcessItem>>();
        foreach (var item in excel.ProcessItems)
        {
            var key = item.Code ?? string.Empty;
            if (!excelByCode.TryGetValue(key, out var q))
                excelByCode[key] = q = new Queue<ProcessItem>();
            q.Enqueue(item);
        }

        int rowSeq = 0;
        var matchedExcel = new HashSet<ProcessItem>();

        foreach (var jsonItem in json.ProcessItems)
        {
            ProcessItem? excelItem = null;
            if (excelByCode.TryGetValue(jsonItem.Code ?? string.Empty, out var q) && q.Count > 0)
            {
                excelItem = q.Dequeue();
                matchedExcel.Add(excelItem);
            }
            DiffItemRows(sheetKey, jsonItem, excelItem, diffs, ref rowSeq);
        }

        // Excel items with no JSON counterpart were added externally — report all their rows.
        foreach (var excelItem in excel.ProcessItems)
        {
            if (matchedExcel.Contains(excelItem)) continue;
            DiffItemRows(sheetKey, null, excelItem, diffs, ref rowSeq);
        }
    }

    private static readonly IReadOnlyList<PfmeaRow> EmptyRows = Array.Empty<PfmeaRow>();

    private static void DiffItemRows(
        string sheetKey, ProcessItem? jsonItem, ProcessItem? excelItem, List<FieldDiff> diffs, ref int rowSeq)
    {
        IReadOnlyList<PfmeaRow> jsonRows = jsonItem?.Rows ?? EmptyRows;
        IReadOnlyList<PfmeaRow> excelRows = excelItem?.Rows ?? EmptyRows;
        var max = Math.Max(jsonRows.Count, excelRows.Count);

        for (int i = 0; i < max; i++)
        {
            var j = i < jsonRows.Count ? jsonRows[i] : null;
            var e = i < excelRows.Count ? excelRows[i] : null;
            var idx = rowSeq++;

            if (j == null && e != null)
            {
                AddAllAsMismatch(sheetKey, idx, e, valueFromJson: false, diffs);
                continue;
            }
            if (e == null && j != null)
            {
                AddAllAsMismatch(sheetKey, idx, j, valueFromJson: true, diffs);
                continue;
            }
            if (j == null || e == null) continue;

            CompareFields(sheetKey, idx, j, e, diffs);
        }
    }

    private static void AddAllAsMismatch(string sheet, int idx, PfmeaRow row, bool valueFromJson, List<FieldDiff> diffs)
    {
        foreach (var (field, value) in EnumerateFields(row))
        {
            if (string.IsNullOrEmpty(value)) continue;
            diffs.Add(new FieldDiff(
                sheet, idx, row.ProcessItemCode, row.ProcessItemName,
                field,
                valueFromJson ? value : null,
                valueFromJson ? null : value));
        }
    }

    private static void CompareFields(string sheet, int idx, PfmeaRow j, PfmeaRow e, List<FieldDiff> diffs)
    {
        foreach (var (field, jv, ev) in EnumerateFieldPairs(j, e))
        {
            if (!ValueNormalizer.AreEquivalent(jv, ev))
            {
                diffs.Add(new FieldDiff(
                    sheet, idx,
                    j.ProcessItemCode ?? e.ProcessItemCode,
                    j.ProcessItemName ?? e.ProcessItemName,
                    field, jv, ev));
            }
        }
    }

    private static IEnumerable<(string Field, string? Value)> EnumerateFields(PfmeaRow r)
    {
        // Derived from the single canonical column table (Excel-column order), so a column added or
        // moved there is automatically picked up by sync diffing too.
        foreach (var col in PfmeaColumns.All)
            yield return (col.Property, col.Get(r));
    }

    private static IEnumerable<(string Field, string? Json, string? Excel)> EnumerateFieldPairs(PfmeaRow j, PfmeaRow e)
    {
        var jf = EnumerateFields(j).ToList();
        var ef = EnumerateFields(e).ToList();
        for (int i = 0; i < jf.Count; i++)
        {
            yield return (jf[i].Field, jf[i].Value, ef[i].Value);
        }
    }
}
