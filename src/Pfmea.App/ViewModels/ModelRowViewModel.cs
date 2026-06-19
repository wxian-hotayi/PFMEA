using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Services.Models;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;

namespace Pfmea.App.ViewModels;

/// <summary>
/// One row in the Models list. Wraps the immutable <see cref="ModelSummary"/> and adds the live,
/// auto-refreshed sync standing (status pill + validation tooltip) shown in the Sync Status column.
/// </summary>
public partial class ModelRowViewModel : ObservableObject
{
    public string Name { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset LastModifiedAt { get; }

    /// <summary>True for a manually-added Excel that has no model JSON and could not be auto-imported
    /// (shown as a flagged, non-editable row). False for a real, JSON-backed model.</summary>
    public bool IsOrphan { get; private init; }

    [ObservableProperty] private int _totalRows;

    /// <summary>Latest sync standing of this model's Excel vs its JSON / the Masterlist.</summary>
    [ObservableProperty] private SyncState _syncStatus = SyncState.NoXlsx;

    /// <summary>Drift count when Drifted; validation-error count when Invalid (drives the pill text).</summary>
    [ObservableProperty] private int _statusCount;

    /// <summary>Multi-line validation detail shown as the status cell tooltip when Invalid; else null.</summary>
    [ObservableProperty] private string? _validationSummary;

    public ModelRowViewModel(ModelSummary summary)
    {
        Name = summary.Name;
        CreatedAt = summary.CreatedAt;
        LastModifiedAt = summary.LastModifiedAt;
        TotalRows = summary.TotalRows;
    }

    private ModelRowViewModel(string name) => Name = name;

    /// <summary>Builds a flagged row for a manually-added Excel that could not be auto-imported.</summary>
    public static ModelRowViewModel Orphan(string name, string reason) => new(name)
    {
        IsOrphan = true,
        SyncStatus = SyncState.NotImportable,
        ValidationSummary = reason,
    };

    /// <summary>Builds a row for a manually-added Excel (valid PFMEA workbook) that has no JSON yet —
    /// offered for the user to build from the Masterlist rather than auto-imported.</summary>
    public static ModelRowViewModel Importable(string name) => new(name)
    {
        IsOrphan = true,
        SyncStatus = SyncState.Importable,
        ValidationSummary = "This Excel has no data file yet. Click to build the model from the Masterlist.",
    };

    /// <summary>Builds a flagged row for a model whose JSON (data file) was deleted while its Excel remains.</summary>
    public static ModelRowViewModel MissingData(string name) => new(name)
    {
        IsOrphan = true,
        SyncStatus = SyncState.MissingData,
        ValidationSummary = "The model's data file (JSON) is missing. Click to rebuild it from the Excel, or use Delete Model to remove it.",
    };

    /// <summary>Applies a freshly computed status (called on load and on each poll).</summary>
    public void ApplyStatus(ModelSyncStatus status)
    {
        SyncStatus = status.State;
        StatusCount = status.State == SyncState.Invalid ? status.ValidationErrors.Count : status.MismatchCount;
        ValidationSummary = status.ValidationErrors.Count > 0
            ? string.Join("\n", status.ValidationErrors)
            : null;
    }
}
