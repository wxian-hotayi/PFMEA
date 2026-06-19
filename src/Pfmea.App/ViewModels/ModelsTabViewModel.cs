using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.App.Views;
using Pfmea.App.Views.Dialogs;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Models;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;

namespace Pfmea.App.ViewModels;

public partial class ModelsTabViewModel : ObservableObject
{
    private readonly IModelService _models;
    private readonly IPfmeaRepository _masterlistRepo;
    private readonly IExcelReader _reader;
    private readonly PathContext _pathContext;
    private readonly IEditLockService _lockService;
    private readonly IHistoryService _history;
    private readonly MasterlistGateway _gateway;
    private readonly ModelPathResolver _modelPaths;

    /// <summary>Snapshot of the model folder (JSON names + xlsx names/timestamps) at the last list
    /// build, so the 10s poll re-lists only when something on disk actually changed.</summary>
    private string _lastDiskSignature = string.Empty;

    /// <summary>Names of models shown as real (JSON-backed) during this session. If one of these later
    /// has only an Excel (its JSON was deleted), it's flagged MissingData instead of silently rebuilt —
    /// which is how a deleted JSON is told apart from a freshly-dropped Excel. Reset on customer switch.</summary>
    private readonly HashSet<string> _knownModels = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<ModelRowViewModel> Models { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ViewCommand))]
    [NotifyCanExecuteChangedFor(nameof(HistoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckSyncCommand))]
    private ModelRowViewModel? _selectedModel;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddModelCommand))]
    private string? _customer;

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
        // Built from existing deps (no ctor-signature change). Legacy layout -> delegates to masterlistRepo
        // (behaviour unchanged); merged layout -> per-customer projection of the global store.
        _gateway = new MasterlistGateway(new PpapStorageMode(pathContext), masterlistRepo, new MergedMasterlistStore(pathContext));
        _modelPaths = new ModelPathResolver(pathContext); // legacy paths in the legacy layout -> behaviour unchanged
    }

    public void Load(string customer)
    {
        Customer = customer;
        Refresh();
    }

    public void ClearAll()
    {
        Customer = null;
        Models.Clear();
        _lastDiskSignature = string.Empty;
        _knownModels.Clear();
        SelectedModel = null;
    }

    /// <summary>
    /// Rebuilds the list from disk: auto-imports any importable manually-added Excel (creating its
    /// JSON), lists JSON-backed models (hiding ones whose Excel was deleted), then appends a flagged
    /// row for each manually-added Excel that could NOT be imported. Runs on page load and whenever
    /// the 10s poll detects an on-disk change. No Refresh button — this is fully automatic.
    /// </summary>
    private void Refresh()
    {
        var previouslySelected = SelectedModel?.Name;

        Models.Clear();
        SelectedModel = null;
        if (Customer == null) { _lastDiskSignature = string.Empty; return; }

        // Reconcile manually-added Excels (none are auto-imported): importable PFMEA workbooks are
        // offered as "Importable", non-PFMEA files flagged NotImportable, and a known model (shown
        // earlier this session) that now has only an Excel = its JSON was deleted -> flagged MissingData.
        var orphans = _models.SyncOrphans(Customer, _knownModels);

        foreach (var m in _models.ListModels(Customer))
        {
            // The Excel is the user-facing deliverable: if it was deleted, treat the model as gone and
            // hide it (no Excel = not listable / not editable).
            if (!ModelXlsxExists(m.Name)) continue;
            Models.Add(new ModelRowViewModel(m));
            _knownModels.Add(m.Name); // remember real models so a later JSON deletion can be caught
        }

        ComputeAllStatuses(); // immediate JSON↔Excel status for every listed model

        var listed = Models.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Flag models whose data (JSON) went missing while their Excel remains.
        foreach (var name in orphans.MissingData)
            if (!listed.Contains(name))
                Models.Add(ModelRowViewModel.MissingData(name));

        // Offer importable manually-added files (valid PFMEA workbooks with no JSON) — NOT auto-imported.
        foreach (var name in orphans.Importable)
            if (!listed.Contains(name))
                Models.Add(ModelRowViewModel.Importable(name));

        // Flag un-importable manually-added files (skip any that just became a real model).
        foreach (var issue in orphans.NotImportable)
            if (!listed.Contains(issue.Name))
                Models.Add(ModelRowViewModel.Orphan(issue.Name, issue.Reason));

        if (previouslySelected != null)
            SelectedModel = Models.FirstOrDefault(r => string.Equals(r.Name, previouslySelected, StringComparison.OrdinalIgnoreCase));

        _lastDiskSignature = DiskSignature(); // baseline AFTER imports so the next poll is stable
    }

    /// <summary>Full status pass: loads the Masterlist once, checks every listed model.</summary>
    private void ComputeAllStatuses()
    {
        if (Customer == null) return;
        var masterlist = LoadMasterlist();
        foreach (var row in Models.Where(r => !r.IsOrphan))
            RefreshRowStatus(row, masterlist);
    }

    /// <summary>
    /// 10s poll (only while the Models page is shown): re-lists when anything in THIS folder changed on
    /// disk — a model added/edited/removed by another user, or a manually-dropped Excel. Scoped to the
    /// current folder; a list has no unsaved state, so it refreshes silently (selection preserved).
    /// </summary>
    public void PollStatuses()
    {
        if (Customer == null) return;
        if (DiskSignature() != _lastDiskSignature) Refresh();
    }

    /// <summary>
    /// Cheap fingerprint of the per-customer models container — every model folder's JSON name plus its
    /// Excel name + timestamp, plus any loose import-candidate xlsx. Changes when a model is added/removed/
    /// edited or an Excel is dropped in, without deserializing. Routed through <see cref="ModelPathResolver"/>
    /// so it watches the correct folder in both layouts (legacy <c>Model List/</c> and merged
    /// <c>Models/{customer}/</c>) — mirroring what the list actually enumerates.
    /// </summary>
    private string DiskSignature()
    {
        if (Customer == null) return string.Empty;
        var sb = new StringBuilder();

        var root = _modelPaths.ModelsContainer(Customer);
        if (!Directory.Exists(root)) return string.Empty;

        try
        {
            // Loose xlsx dropped directly into the container (an unbuilt import candidate).
            foreach (var p in Directory.EnumerateFiles(root, "*.xlsx", SearchOption.TopDirectoryOnly)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                if (Path.GetFileName(p).StartsWith("~$")) continue; // Excel lock files
                sb.Append("X:").Append(Path.GetFileName(p)).Append('@').Append(File.GetLastWriteTimeUtc(p).Ticks).Append('|');
            }

            // Each per-model folder: its JSON name + its Excel name/timestamp.
            foreach (var dir in Directory.EnumerateDirectories(root)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(dir);
                if (File.Exists(_modelPaths.ModelJsonPath(Customer, name)))
                    sb.Append("J:").Append(name).Append('|');

                var xlsx = _modelPaths.ModelXlsxPath(Customer, name);
                if (File.Exists(xlsx) && !Path.GetFileName(xlsx).StartsWith("~$"))
                    sb.Append("X:").Append(name).Append('@').Append(File.GetLastWriteTimeUtc(xlsx).Ticks).Append('|');
            }
        }
        catch { /* transient — retry next tick */ }

        return sb.ToString();
    }

    private void RefreshRowStatus(ModelRowViewModel row, PfmeaMasterList? masterlist)
    {
        if (Customer == null || row.IsOrphan) return; // orphan/missing-data rows keep their flagged status
        row.ApplyStatus(_models.CheckModelSync(Customer, row.Name, masterlist));
        if (ReferenceEquals(row, SelectedModel)) EditCommand.NotifyCanExecuteChanged(); // sync state gates Edit
    }

    private bool ModelXlsxExists(string modelName) =>
        Customer != null && File.Exists(_modelPaths.ModelXlsxPath(Customer, modelName));

    private bool HasCustomer() => !string.IsNullOrEmpty(Customer);
    private bool HasSelection() => SelectedModel != null;

    /// <summary>Edit is allowed only when the selected model's Excel and JSON are in sync (or empty).
    /// A drifted or validation-failed model must be reconciled (via the clickable status) first.</summary>
    private bool CanEdit() =>
        SelectedModel != null &&
        (SelectedModel.SyncStatus == SyncState.InSync || SelectedModel.SyncStatus == SyncState.Empty);

    /// <summary>Loads the active customer's Masterlist (source of available process items), or null.
    /// Routed through <see cref="MasterlistGateway"/>: legacy = the per-customer JSON; merged = the
    /// per-customer projection of the global store.</summary>
    private PfmeaMasterList? LoadMasterlist()
    {
        if (Customer == null) return null;
        if (!_gateway.Exists(Customer)) return null;
        var res = _gateway.LoadForCustomer(Customer);
        return res.IsSuccess ? res.Value : null;
    }

    private string MasterlistXlsxPath(PfmeaMasterList masterlist)
    {
        if (_gateway.IsMigrated)
            // G3: derive the 35-col single-customer model template from the single merged workbook
            // (Master_list/Master_excel/Masterlist.xlsx); the per-customer 35-col workbooks no longer exist.
            // Header colours for the model view also come from this derived 35-col template.
            return Pfmea.Services.Excel.ModelTemplateBuilder.FromMergedMaster(_pathContext.Ppap);

        var rel = masterlist.Metadata.LinkedXlsxRelativePath;
        return string.IsNullOrWhiteSpace(rel) || Customer == null
            ? string.Empty
            : _pathContext.Paths.ResolveXlsx(Customer, rel);
    }

    [RelayCommand(CanExecute = nameof(HasCustomer))]
    private void AddModel()
    {
        if (Customer == null) return;

        var masterlist = LoadMasterlist();
        if (masterlist == null)
        {
            MessageBox.Show(
                "This customer has no Masterlist PFMEA data to build a model from.",
                "Add Model", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var nameDlg = new AddModelDialog(Models.Select(m => m.Name).ToList(), Customer)
        {
            Owner = Application.Current?.MainWindow
        };
        if (nameDlg.ShowDialog() != true) return;

        var draft = new PfmeaMasterList
        {
            Customer = Customer,
            Cover = CloneCover(masterlist.Cover),
        };

        OpenCreationWindow(nameDlg.ResultName, draft, masterlist, isExistingModel: false);
    }

    private void OpenCreationWindow(
        string modelName, PfmeaMasterList draft, PfmeaMasterList masterlist, bool isExistingModel)
    {
        if (Customer == null) return;

        var xlsxPath = MasterlistXlsxPath(masterlist);
        var headerColors = ReadHeaderColors(xlsxPath);

        var vm = new ModelCreationViewModel(
            _models, Customer, modelName, draft, masterlist, xlsxPath, headerColors, isExistingModel);
        var win = new ModelCreationWindow(vm) { Owner = Application.Current?.MainWindow };
        var ok = win.ShowDialog();
        if (ok == true) Refresh();
    }

    private IReadOnlyDictionary<string, List<string?>>? ReadHeaderColors(string xlsxPath)
    {
        if (string.IsNullOrWhiteSpace(xlsxPath) || !System.IO.File.Exists(xlsxPath)) return null;
        var res = _reader.ReadHeaderColors(xlsxPath);
        return res.IsSuccess ? res.Value : null;
    }

    private static PfmeaCoverInfo CloneCover(PfmeaCoverInfo? source)
    {
        if (source == null) return new PfmeaCoverInfo();
        var json = JsonSerializer.Serialize(source);
        return JsonSerializer.Deserialize<PfmeaCoverInfo>(json) ?? new PfmeaCoverInfo();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void History()
    {
        if (SelectedModel == null || Customer == null) return;
        var customer = Customer;
        var modelName = SelectedModel.Name;
        var revs = _history.ListModelRevisions(customer, modelName);

        var masterlist = LoadMasterlist();
        var headerColors = masterlist != null ? ReadHeaderColors(MasterlistXlsxPath(masterlist)) : null;

        Func<int, PfmeaMasterList?> load = n => _history.LoadModelRevision(customer, modelName, n);
        var ctx = new RevisionHistoryContext
        {
            Title = modelName,
            HeaderColors = headerColors,
            View = n => Pfmea.App.Views.RevisionWindows.View(n, modelName, headerColors, load),
            Compare = (a, b) => Pfmea.App.Views.RevisionWindows.Compare(a, b, headerColors, load),
            Restore = n => RestoreModelRevision(customer, modelName, n),
        };

        var vm = new RevisionHistoryViewModel(ctx, revs);
        Pfmea.App.Views.RevisionWindows.OpenHistory(vm);
    }

    /// <summary>
    /// Restores a model to an earlier revision, partial + content-protected: process items whose only
    /// difference from the current Masterlist is Special-row selection/order revert; items whose content
    /// the Masterlist has since changed are shown (RestoreConflictsDialog) and kept at their current
    /// version. Returns true when a restore was saved (so the history window closes).
    /// </summary>
    private bool RestoreModelRevision(string customer, string modelName, int number)
    {
        var target = _history.LoadModelRevision(customer, modelName, number);
        if (target == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var masterlist = LoadMasterlist();
        if (masterlist == null)
        {
            MessageBox.Show(
                "Restoring a model needs the customer's Masterlist (to protect its content), but it was not found.",
                "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var loadCurrent = _models.LoadModel(customer, modelName);
        if (!loadCurrent.IsSuccess || loadCurrent.Value == null)
        {
            MessageBox.Show(loadCurrent.ErrorMessage ?? "Could not load the model.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        var plan = ModelRestorePlanner.Plan(target, masterlist, loadCurrent.Value);

        // Nothing would actually change — don't create a no-op revision; tell the user why.
        if (!plan.ChangesAnything)
        {
            if (plan.AnyConflicts)
                MessageBox.Show(
                    "Nothing was restored. The selected revision differs from the current model only in process " +
                    "item(s) the Masterlist has changed since then, which can't be reverted: " +
                    $"{string.Join(", ", plan.Conflicts.Select(c => c.Code))}.\n\n" +
                    "No new revision was created.",
                    "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show("This is already the latest revision — nothing to restore.",
                    "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (plan.AnyConflicts)
        {
            var dlg = new Pfmea.App.Views.Dialogs.RestoreConflictsDialog(modelName, number, plan)
            {
                Owner = Application.Current?.MainWindow
            };
            if (dlg.ShowDialog() != true) return false;
        }
        else
        {
            var confirm = MessageBox.Show(
                $"Restore “{modelName}” to Rev {number:000}? This reverts {plan.RevertedItems.Count} process item(s).",
                "Restore Revision", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.OK) return false;
        }

        if (_models.IsModelXlsxLocked(customer, modelName))
        {
            MessageBox.Show(
                "The model's Excel file is currently open.\nPlease close it before restoring.",
                "Excel File Locked", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var details = plan.AnyConflicts
            ? $"{plan.RevertedItems.Count} item(s) reverted; kept current: {string.Join(", ", plan.Conflicts.Select(c => c.Code))}"
            : $"{plan.RevertedItems.Count} item(s) reverted";

        var save = _models.SaveModel(customer, modelName, MasterlistXlsxPath(masterlist), plan.Result,
            new AuditContext("Restore Revision", modelName, details));
        if (!save.IsSuccess)
        {
            MessageBox.Show(save.ErrorMessage ?? "Restore failed.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        Refresh();
        return true;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void View()
    {
        if (SelectedModel == null || Customer == null) return;

        var load = _models.LoadModel(Customer, SelectedModel.Name);
        if (!load.IsSuccess)
        {
            MessageBox.Show(load.ErrorMessage ?? "Could not load the model.", "View Model",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var masterlist = LoadMasterlist();
        var headerColors = masterlist != null ? ReadHeaderColors(MasterlistXlsxPath(masterlist)) : null;

        var vm = new ModelViewViewModel(SelectedModel.Name, load.Value!, headerColors);
        var win = new ModelViewWindow(vm) { Owner = Application.Current?.MainWindow };
        win.ShowDialog();
    }

    /// <summary>
    /// Clicking a model's sync status: reconcile a drifted model (same dialog as the Masterlist), offer
    /// to repair a validation-failed one by rewriting its Excel from the saved data, or confirm an
    /// in-sync one. Once a model is back in sync, Edit becomes available.
    /// </summary>
    [RelayCommand]
    private void CheckSync(ModelRowViewModel? model)
    {
        if (model == null || Customer == null) return;

        switch (model.SyncStatus)
        {
            case SyncState.MissingData:
                var doRebuild = Pfmea.App.Views.Dialogs.ConfirmDialog.Show(
                    Application.Current?.MainWindow,
                    "Model Data Missing",
                    $"The data file (JSON) for '{model.Name}' is missing — it was deleted, but the Excel is still here.\n\n" +
                    "Rebuild the model from the Masterlist? The Excel is read only to find its process items; the rows and cover are rebuilt from the Masterlist, and the Excel is regenerated to match. (Choose Cancel to leave it, or use Delete Model to remove the Excel too.)",
                    "Rebuild JSON/Excel");
                if (doRebuild)
                {
                    var res = _models.ImportFromXlsx(Customer, _modelPaths.ModelXlsxPath(Customer, model.Name));
                    if (!res.IsSuccess)
                        MessageBox.Show(res.ErrorMessage ?? "Rebuild failed.", "Rebuild",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    Refresh();
                }
                return;

            case SyncState.Importable:
                var doBuild = Pfmea.App.Views.Dialogs.ConfirmDialog.Show(
                    Application.Current?.MainWindow,
                    "Build Model From Masterlist",
                    $"'{model.Name}' is a manually-added Excel with no data file (JSON) yet.\n\n" +
                    "Build the model from the Masterlist? The Excel is read only to find its process items (by Code); the rows and cover are taken from the Masterlist (General rows only), and the Excel is regenerated to match. Nothing is created until you confirm.",
                    "Rebuild JSON/Excel");
                if (doBuild)
                {
                    var built = _models.ImportFromXlsx(Customer, _modelPaths.ModelXlsxPath(Customer, model.Name));
                    if (!built.IsSuccess)
                        MessageBox.Show(built.ErrorMessage ?? "Build failed.", "Build",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    Refresh();
                }
                return;

            case SyncState.NotImportable:
                MessageBox.Show(
                    $"'{model.Name}' is a manually-added Excel that is not a valid PFMEA workbook:\n\n" +
                    $"{model.ValidationSummary}\n\n" +
                    "Fix the file so it has the SMT / BE / Shipping sheets, then click it to build the model — or delete it.",
                    "Cannot Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;

            case SyncState.Invalid:
                var fix = MessageBox.Show(
                    $"'{model.Name}' has structural validation errors in its Excel:\n\n" +
                    $"{model.ValidationSummary}\n\n" +
                    "Rewrite the Excel from the saved model data to fix this? Your saved data is unchanged.",
                    "Model Validation Failed", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (fix == MessageBoxResult.OK) ApplyAndReport(model.Name, SyncDirection.UseJson);
                return;

            case SyncState.Drifted:
                OpenModelReconcile(model.Name);
                return;

            default: // InSync / Empty / NoXlsx
                MessageBox.Show($"'{model.Name}' is in sync — its data and Excel match.",
                    "In sync", MessageBoxButton.OK, MessageBoxImage.Information);
                RefreshSelectedStatus(model.Name);
                return;
        }
    }

    private void OpenModelReconcile(string modelName)
    {
        if (Customer == null) return;

        var reportRes = _models.BuildModelSyncReport(Customer, modelName);
        if (!reportRes.IsSuccess || reportRes.Value == null)
        {
            MessageBox.Show(reportRes.ErrorMessage ?? "Could not build the sync report.", "Sync",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var report = reportRes.Value;
        if (!report.HasMismatches)
        {
            MessageBox.Show($"'{modelName}' is in sync.", "In sync", MessageBoxButton.OK, MessageBoxImage.Information);
            RefreshSelectedStatus(modelName);
            return;
        }

        var dlgVm = new SyncReportDialogViewModel(report, defaultUseExcel: false, allowUseExcel: false);
        var dlg = new SyncReportDialog { DataContext = dlgVm, Owner = Application.Current?.MainWindow };
        dlgVm.OnRequestClose += dlg.Close;
        dlg.ShowDialog();
        if (dlgVm.DialogResult != true) return;

        var direction = dlgVm.Decisions.Count > 0 ? dlgVm.Decisions[0].Direction : SyncDirection.Skip;
        ApplyAndReport(modelName, direction);
    }

    private void ApplyAndReport(string modelName, SyncDirection direction)
    {
        if (Customer == null || direction == SyncDirection.Skip) return;

        var res = _models.ApplyModelSync(Customer, modelName, direction);
        if (!res.IsSuccess)
            MessageBox.Show(
                (res.ErrorMessage ?? "Sync failed.") +
                "\n\nIf the model's Excel file is open, close it and try again.",
                "Sync", MessageBoxButton.OK, MessageBoxImage.Warning);

        RefreshSelectedStatus(modelName); // recompute status + re-evaluate Edit enablement
    }

    /// <summary>Recomputes one model row's status (and the Edit gate) after a reconcile.</summary>
    private void RefreshSelectedStatus(string? modelName = null)
    {
        var name = modelName ?? SelectedModel?.Name;
        if (Customer == null || name == null) return;
        var row = Models.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (row == null) { Refresh(); return; }
        RefreshRowStatus(row, LoadMasterlist());
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit()
    {
        if (SelectedModel == null || Customer == null) return;

        var masterlist = LoadMasterlist();
        if (masterlist == null)
        {
            MessageBox.Show(
                "Editing a model requires the customer's Masterlist (to re-derive Special rows), but it was not found.",
                "Edit Model", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Cross-user edit lock for this model. If another user holds it, open read-only View instead.
        var lockPath = _modelPaths.ModelEditLockPath(Customer, SelectedModel.Name);
        var editLock = _lockService.TryAcquire(lockPath);
        if (editLock == null)
        {
            var holder = _lockService.GetHolder(lockPath);
            MessageBox.Show(
                $"This model is currently being edited by {holder ?? "another user"}.\n\nOpening read-only.",
                "Model Locked", MessageBoxButton.OK, MessageBoxImage.Information);
            View();
            return;
        }

        try
        {
            var load = _models.LoadModel(Customer, SelectedModel.Name);
            if (!load.IsSuccess)
            {
                MessageBox.Show(load.ErrorMessage ?? "Could not load the model.", "Edit Model",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            OpenCreationWindow(SelectedModel.Name, load.Value!, masterlist, isExistingModel: true);
        }
        finally
        {
            editLock.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteModel()
    {
        if (SelectedModel == null || Customer == null) return;

        var confirm = MessageBox.Show(
            "Are you sure you want to delete this model? This action cannot be undone.",
            "Confirm Delete Model",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return;

        var res = _models.DeleteModel(Customer, SelectedModel.Name);
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Delete failed.", "Delete Model",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        _knownModels.Remove(SelectedModel.Name); // forget it, so a future re-drop imports instead of flagging
        Refresh();
    }
}
