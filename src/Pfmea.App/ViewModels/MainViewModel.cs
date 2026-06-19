using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Pfmea.App.Services;
using Pfmea.App.Views.Dialogs;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
using Pfmea.Services.Excel;
using Pfmea.Services.Folder;
using Pfmea.Services.Models;
using Pfmea.Services.Revisions;
using Pfmea.Services.Storage;
using Pfmea.Services.Sync;

namespace Pfmea.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly ICustomerFolderScanner _scanner;
    private readonly IPfmeaRepository _repo;
    private readonly MasterlistGateway _gateway;
    private readonly MergedMasterlistStore _mergedStore;
    private readonly IExcelMasterlistReader _excelMasterlist;
    private readonly ISyncService _sync;
    private readonly IExcelWriter _writer;
    private readonly IExcelReader _reader;
    private readonly IModelService _modelService;
    private readonly IEditLockService _lockService;
    private readonly IHistoryService _history;
    private readonly PathContext _pathContext;
    private readonly UserSettings _settings;
    private PfmeaMasterList? _currentMasterList;

    /// <summary>Maps each sheet key ("SMT"/"BE"/"Shipping") to its tab VM. Built once in the ctor.</summary>
    private readonly Dictionary<string, PfmeaTabViewModel> _tabsByKey;

    /// <summary>Auto sync-check pulse. Re-checks ONLY the folder currently shown (Masterlist or Models).</summary>
    private readonly DispatcherTimer _syncTimer;
    /// <summary>Last-seen write time of the Masterlist xlsx, so a poll only re-diffs when it changed externally.</summary>
    private DateTime? _lastMasterlistXlsxWrite;
    /// <summary>Write time of the Masterlist JSON that the loaded cache (_currentMasterList) reflects.</summary>
    private DateTime? _loadedJsonWriteUtc;
    /// <summary>JSON version we already prompted the user about, so a stale-cache popup shows once per change.</summary>
    private DateTime? _stalePromptedForWriteUtc;

    public ObservableCollection<string> Customers { get; } = new();
    public ObservableCollection<string> Sections { get; } = new() { "Masterlist", "Models" };
    public ObservableCollection<string> DocTypes { get; } = new() { "PFMEA", "CP", "PF" };

    public CoverTabViewModel CoverTab    { get; } = new();
    public PfmeaTabViewModel SmtTab      { get; } = new("PFMEA (SMT)");
    public PfmeaTabViewModel BeTab       { get; } = new("PFMEA (BE)");
    public PfmeaTabViewModel ShippingTab { get; } = new("PFMEA (Shipping)");
    public ModelsTabViewModel ModelsTab  { get; }

    [ObservableProperty] private string _rootFolder = string.Empty;
    [ObservableProperty] private bool _isRootLoaded;
    [ObservableProperty] private string? _selectedCustomer;
    [ObservableProperty] private string _selectedSection = "Masterlist";
    [ObservableProperty] private string _selectedDocType = "PFMEA";
    [ObservableProperty] private bool _showPfmea;
    [ObservableProperty] private bool _showModels;
    [ObservableProperty] private bool _showPlaceholder;
    [ObservableProperty] private string _placeholderMessage = string.Empty;
    [ObservableProperty] private SyncState _syncState = SyncState.NoXlsx;
    [ObservableProperty] private int _mismatchCount;
    [ObservableProperty] private string _statusMessage = "Pick a root folder to begin.";
    [ObservableProperty] private bool _isBusy;

    /// <summary>Selector entry (top of the list) that shows EVERY customer's rows together, read-only.
    /// Works in both the merged store and legacy/Excel-seed mode (read from Masterlist.xlsx).</summary>
    public const string AllCustomers = "ALL";

    private const string AllViewReadOnlyMessage =
        "Select a specific customer to edit — the \"All customers\" view is read-only.";

    /// <summary>True when the merged "All customers" masterlist view is selected — a read-only view of every
    /// customer's rows (distinguished by the Customer column). Editing/history/restore/models require a
    /// specific customer.</summary>
    public bool IsAllCustomersView => SelectedCustomer == AllCustomers;

    /// <summary>True only for the one functional combination: Masterlist + PFMEA with a customer loaded.
    /// (The "All customers" sentinel counts — the masterlist tabs render it read-only.)</summary>
    public bool IsPfmeaActive =>
        IsRootLoaded
        && SelectedCustomer != null
        && SelectedSection == "Masterlist"
        && SelectedDocType == "PFMEA";

    /// <summary>True for Models + PFMEA with a SPECIFIC customer loaded — shows the Models list page.
    /// Models are per-customer, so the "All customers" view does not apply.</summary>
    public bool IsModelsActive =>
        IsRootLoaded
        && SelectedCustomer != null
        && SelectedCustomer != AllCustomers
        && SelectedSection == "Models"
        && SelectedDocType == "PFMEA";

    public IRelayCommand BrowseRootCommand { get; }
    public IRelayCommand LoadRootCommand { get; }
    public IRelayCommand SyncCommand { get; }
    public IRelayCommand OpenMasterlistHistoryCommand { get; }
    public IRelayCommand OpenMasterlistViewCommand { get; }

    public MainViewModel(
        ICustomerFolderScanner scanner,
        IPfmeaRepository repo,
        ISyncService sync,
        IExcelWriter writer,
        IExcelReader reader,
        IExcelMasterlistReader excelMasterlist,
        IModelService modelService,
        IEditLockService lockService,
        IHistoryService history,
        PathContext pathContext,
        UserSettings settings)
    {
        _scanner = scanner;
        _repo = repo;
        _sync = sync;
        _writer = writer;
        _reader = reader;
        _excelMasterlist = excelMasterlist;
        _modelService = modelService;
        _lockService = lockService;
        _history = history;
        _pathContext = pathContext;
        _settings = settings;
        // Built from existing deps. Legacy layout -> delegates to the per-customer repo (behaviour unchanged);
        // merged layout -> per-customer projection load + write-back into the global store.
        _gateway = new MasterlistGateway(new PpapStorageMode(pathContext), repo, new MergedMasterlistStore(pathContext));
        _mergedStore = new MergedMasterlistStore(pathContext);

        ModelsTab = new ModelsTabViewModel(_modelService, _repo, _reader, _pathContext, _lockService, _history);

        _tabsByKey = new Dictionary<string, PfmeaTabViewModel>
        {
            ["SMT"]      = SmtTab,
            ["BE"]       = BeTab,
            ["Shipping"] = ShippingTab,
        };

        BrowseRootCommand = new RelayCommand(BrowseRoot);
        LoadRootCommand   = new RelayCommand(LoadRoot, () => !string.IsNullOrWhiteSpace(RootFolder));
        // Sync + History are per-customer; disabled in the read-only "All customers" view. The Masterlist
        // View dialog is read-only, so it's allowed (shows all customers' rows).
        SyncCommand       = new RelayCommand(OpenSync, () => IsPfmeaActive && !IsAllCustomersView);
        OpenMasterlistHistoryCommand = new RelayCommand(OpenMasterlistHistory, () => IsPfmeaActive && !IsAllCustomersView);
        OpenMasterlistViewCommand = new RelayCommand(OpenMasterlistView, () => IsPfmeaActive);

        CoverTab.OnSaveRequested += PersistCoverChanges;
        SmtTab.OnRowsApplied      += PersistProcessItemRows;
        BeTab.OnRowsApplied       += PersistProcessItemRows;
        ShippingTab.OnRowsApplied += PersistProcessItemRows;
        SmtTab.OnProcessItemDeleted      += DeleteProcessItemFromSheet;
        BeTab.OnProcessItemDeleted       += DeleteProcessItemFromSheet;
        ShippingTab.OnProcessItemDeleted += DeleteProcessItemFromSheet;
        SmtTab.OnProcessItemCreated      += (item, rows) => CreateProcessItem("SMT", item, rows);
        BeTab.OnProcessItemCreated       += (item, rows) => CreateProcessItem("BE", item, rows);
        ShippingTab.OnProcessItemCreated += (item, rows) => CreateProcessItem("Shipping", item, rows);
        SmtTab.OnProcessItemMoved      += MoveProcessItem;
        BeTab.OnProcessItemMoved       += MoveProcessItem;
        ShippingTab.OnProcessItemMoved += MoveProcessItem;
        SmtTab.IsXlsxLocked      = IsXlsxCurrentlyLocked;
        BeTab.IsXlsxLocked       = IsXlsxCurrentlyLocked;
        ShippingTab.IsXlsxLocked = IsXlsxCurrentlyLocked;
        CoverTab.IsXlsxLocked    = IsXlsxCurrentlyLocked;

        // Cross-user edit lock: each PFMEA tab can take the whole-masterlist lock when opening Detail.
        foreach (var t in new[] { SmtTab, BeTab, ShippingTab })
        {
            t.EditLockService = _lockService;
            t.EditLockPathProvider = MasterlistLockPath;
        }

        if (!string.IsNullOrWhiteSpace(_settings.LastRootFolder) && Directory.Exists(_settings.LastRootFolder))
        {
            RootFolder = _settings.LastRootFolder!;
        }

        // Automatic sync monitoring: every 10s, re-check the folder the user is currently viewing
        // (and only that folder). The indicator updates on its own; nothing is auto-applied.
        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _syncTimer.Tick += OnSyncTimerTick;
        _syncTimer.Start();
    }

    /// <summary>
    /// Timer pulse: refresh the sync status of whichever folder is on screen. Masterlist re-diffs only
    /// when its xlsx changed on disk; Models re-checks just the model files that changed. Any other
    /// view (placeholder / nothing loaded) does no I/O. Exceptions are swallowed so a transient file
    /// state (e.g. mid-save by another process) can never crash the app from a background tick.
    /// </summary>
    private void OnSyncTimerTick(object? sender, EventArgs e)
    {
        try
        {
            if (IsBusy) return;
            if (IsPfmeaActive)
            {
                CheckMasterlistCacheStale(); // disk JSON vs loaded cache (another user's changes)
                PollMasterlistSync();        // xlsx vs JSON drift indicator
            }
            else if (IsModelsActive)
            {
                ModelsTab.PollStatuses();
            }
        }
        catch
        {
            // Never let a background sync pulse surface as an unhandled exception.
        }
    }

    /// <summary>Re-diffs the Masterlist only when its linked xlsx changed since the last check (mtime guard).</summary>
    private void PollMasterlistSync()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;
        var rel = _currentMasterList.Metadata.LinkedXlsxRelativePath;
        if (string.IsNullOrWhiteSpace(rel)) return;

        var xlsxPath = _pathContext.Paths.ResolveXlsx(SelectedCustomer, rel);
        DateTime? write = File.Exists(xlsxPath) ? File.GetLastWriteTimeUtc(xlsxPath) : null;
        if (Nullable.Equals(write, _lastMasterlistXlsxWrite)) return; // unchanged — skip the full diff

        RunSyncCheck(); // updates the pill (and re-records the write time below)
    }

    /// <summary>
    /// Detects when the Masterlist JSON on disk has changed since the loaded cache was last
    /// read/saved — i.e. another user/instance updated it — and offers to refresh. Shows the prompt at
    /// most once per on-disk version; defers while a dialog is open; and warns (rather than offering to
    /// refresh) when the user has unsaved cover edits that a reload would discard.
    /// </summary>
    private void CheckMasterlistCacheStale()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;

        var current = JsonWriteTime();
        if (current == null) return;                                       // no JSON to compare against
        if (Nullable.Equals(current, _loadedJsonWriteUtc)) return;         // cache matches disk
        if (Nullable.Equals(current, _stalePromptedForWriteUtc)) return;   // already prompted for this version

        // Don't interrupt an open editing/viewing dialog — re-check on a later tick once it closes.
        if (HasOpenDialog()) return;

        _stalePromptedForWriteUtc = current; // prompt once per distinct on-disk version

        if (CoverTab.IsDirty)
        {
            MessageBox.Show(
                "New updates from another user have been detected.\n\n" +
                "You currently have unsaved changes.\n\n" +
                "Refreshing now may overwrite your work.\n\n" +
                "Please save or discard your changes before refreshing.",
                "Updated Data Available",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var choice = MessageBox.Show(
            "New updates have been detected from another user.\n\n" +
            "The data currently displayed is no longer the latest version.\n\n" +
            "Would you like to refresh and load the latest data?",
            "Updated Data Available",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Information);

        if (choice == MessageBoxResult.OK)
            Read(); // reload JSON + rebind tabs; BindMasterList re-baselines the cache version
    }

    /// <summary>True when a dialog / secondary window is open over the main window, so background
    /// prompts are deferred (and never stack on top of a modal the user is interacting with).</summary>
    private static bool HasOpenDialog()
    {
        var app = Application.Current;
        if (app == null) return false;
        int visible = 0;
        foreach (Window w in app.Windows)
            if (w.IsVisible) visible++;
        return visible > 1; // main window + at least one dialog
    }

    private void RecordMasterlistXlsxWrite()
    {
        _lastMasterlistXlsxWrite = null;
        if (_currentMasterList == null || SelectedCustomer == null) return;
        var rel = _currentMasterList.Metadata.LinkedXlsxRelativePath;
        if (string.IsNullOrWhiteSpace(rel)) return;
        var xlsxPath = _pathContext.Paths.ResolveXlsx(SelectedCustomer, rel);
        if (File.Exists(xlsxPath)) _lastMasterlistXlsxWrite = File.GetLastWriteTimeUtc(xlsxPath);
    }

    /// <summary>Last-write time of the Masterlist on disk (for the cross-user stale-cache poll), or null.
    /// Merged layout: watch the single Masterlist.json — every merged write/restore bumps its LastModifiedAt,
    /// so another user's edit is detected. Legacy layout: the per-customer JSON (unchanged).</summary>
    private DateTime? JsonWriteTime()
    {
        if (SelectedCustomer == null) return null;
        var path = _gateway.IsMigrated
            ? _pathContext.Ppap.MasterlistJsonPath
            : _pathContext.Paths.PfmeaJsonPath(SelectedCustomer);
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null;
    }

    /// <summary>
    /// Records the on-disk JSON version that the loaded cache now reflects. Called after we load or save
    /// the Masterlist, so the cache-staleness poll only fires for changes made by ANOTHER user/instance.
    /// </summary>
    private void RecordLoadedJsonStamp()
    {
        _loadedJsonWriteUtc = JsonWriteTime();
        _stalePromptedForWriteUtc = null; // the cache is current again — allow future stale prompts
    }

    /// <summary>Saves the current Masterlist JSON and re-baselines the cache version so our own write
    /// isn't later mistaken for another user's change.</summary>
    private Result SaveMasterlist()
    {
        var res = _gateway.SaveForCustomer(_currentMasterList!);
        if (res.IsSuccess) RecordLoadedJsonStamp();
        return res;
    }

    /// <summary>Saves the Masterlist, then (on success) snapshots a revision and appends an audit
    /// entry describing the action. The parameterless overload stays snapshot-free for load-time
    /// auto-imports that must not create revisions.</summary>
    private Result SaveMasterlist(AuditContext audit)
    {
        var res = SaveMasterlist();
        if (!res.IsSuccess || SelectedCustomer == null) return res;

        if (_gateway.IsMigrated)
        {
            // Merged layout: a masterlist edit is a global merged revision (whole-merged snapshot); the audit
            // entry is tagged with the editing customer.
            var rev = _history.RecordMergedMasterlistRevision(audit.Action, audit.Details);
            _history.AppendMergedMasterlistAudit(new AuditEntry(
                DateTimeOffset.UtcNow, Environment.UserName, audit.Action, audit.Target, audit.Details,
                audit.AffectedModels ?? Array.Empty<string>(), rev, SelectedCustomer));
        }
        else
        {
            var rev = _history.RecordMasterlistRevision(SelectedCustomer);
            _history.AppendMasterlistAudit(SelectedCustomer, new AuditEntry(
                DateTimeOffset.UtcNow, Environment.UserName, audit.Action, audit.Target, audit.Details,
                audit.AffectedModels ?? Array.Empty<string>(), rev));
        }
        return res;
    }

    private bool IsXlsxCurrentlyLocked()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return false;

        var xlsxRel = _currentMasterList.Metadata.LinkedXlsxRelativePath;
        if (string.IsNullOrWhiteSpace(xlsxRel)) return false;

        var xlsxPath = _pathContext.Paths.ResolveXlsx(SelectedCustomer, xlsxRel);
        if (!File.Exists(xlsxPath)) return false;

        return _writer.IsLocked(xlsxPath);
    }

    private bool IsXlsxLockedWarn()
    {
        if (!IsXlsxCurrentlyLocked()) return false;

        MessageBox.Show(
            "The masterlist Excel file is currently open.\n" +
            "Please close the file before applying changes.",
            "Excel File Locked",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        StatusMessage = "Excel file is open — changes were not applied.";
        return true;
    }

    /// <summary>
    /// Writes the current in-memory Masterlist through to its linked xlsx when the customer has a linked
    /// workbook that exists on disk. A write failure is surfaced in the status bar but is non-fatal — JSON
    /// is the source of truth and has already been saved. No-op when there is no current list / customer /
    /// linked xlsx. (RestoreMasterlistRevision keeps its own variant: it writes against the just-reloaded
    /// list using the captured customer, before the in-memory state has fully settled.)
    /// </summary>
    private void WriteThroughToXlsx()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;

        if (_gateway.IsMigrated)
        {
            // Merged layout: the deliverable is the single global Master_list.xlsx (all customers, 36-col with
            // the Customer column). Regenerate its PFMEA sheets from the merged store via the merged writer.
            var mergedXlsx = _pathContext.Ppap.MasterExcelPath;
            if (!File.Exists(mergedXlsx)) return; // workbook is created by the migration
            var store = new MergedMasterlistStore(_pathContext);
            var byLine = PPAPStoragePaths.AllLines.ToDictionary(l => l, l => store.LoadCell(DocType.Pfmea, l));
            var mergedRes = new MergedWorkbookBuilder().WriteMerged(mergedXlsx, byLine);
            if (!mergedRes.IsSuccess) StatusMessage = $"Excel update failed: {mergedRes.ErrorMessage}";
            return;
        }

        var xlsxRel = _currentMasterList.Metadata.LinkedXlsxRelativePath;
        if (string.IsNullOrWhiteSpace(xlsxRel)) return;
        var xlsxPath = _pathContext.Paths.ResolveXlsx(SelectedCustomer, xlsxRel);
        if (!File.Exists(xlsxPath)) return;
        var writeRes = _writer.Write(_currentMasterList, xlsxPath);
        if (!writeRes.IsSuccess)
            StatusMessage = $"Excel update failed: {writeRes.ErrorMessage}";
    }

    /// <summary>
    /// Persists cover edits. Returns true only when the JSON save (the source of truth) succeeded;
    /// an Excel write-through failure is non-fatal (surfaced via the status bar and sync drift) and
    /// still counts as success so the data committed to JSON isn't treated as lost.
    /// </summary>
    private bool PersistCoverChanges()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return false;
        if (IsAllCustomersView) { StatusMessage = AllViewReadOnlyMessage; return false; }
        if (IsXlsxLockedWarn()) return false;
        _currentMasterList.Cover = CoverTab.ToCoverInfo();

        var saveRes = SaveMasterlist(new AuditContext("Update Cover Page", "Cover", "Cover updated"));
        if (!saveRes.IsSuccess)
        {
            StatusMessage = $"Save failed: {saveRes.ErrorMessage}";
            return false;
        }

        WriteThroughToXlsx();

        RunSyncCheck();
        return true;
    }

    /// <summary>
    /// Persists row edits for a process item. Before committing, scans existing models that use this
    /// process item and asks the user to confirm (Cancel aborts the whole Apply). On confirm, saves
    /// the Masterlist (JSON + xlsx) then propagates the change least-destructively to those models.
    /// Returns Applied / Failed / Cancelled so the editing dialog reacts correctly.
    /// </summary>
    private ApplyOutcome PersistProcessItemRows(ProcessItem item, IReadOnlyList<PfmeaRow> editedRows)
    {
        if (_currentMasterList == null || SelectedCustomer == null) return ApplyOutcome.Failed;
        if (IsAllCustomersView) { StatusMessage = AllViewReadOnlyMessage; return ApplyOutcome.Cancelled; }
        if (IsXlsxLockedWarn()) return ApplyOutcome.Failed;

        var sheetKey = SheetKeyFor(item);

        // Impact analysis must run BEFORE we mutate anything, so Cancel leaves everything untouched.
        var affected = sheetKey != null
            ? _modelService.FindModelsUsingProcessItem(SelectedCustomer, sheetKey, item.Code)
            : (IReadOnlyList<string>)Array.Empty<string>();
        if (affected.Count > 0 &&
            !ConfirmModelImpact(affected, $"the changes to process item '{item.Code}'"))
        {
            return ApplyOutcome.Cancelled;
        }

        item.Rows.Clear();
        foreach (var r in editedRows)
        {
            r.ProcessItemCode = item.Code;
            r.ProcessItemName = item.Name;
            item.Rows.Add(r);
        }

        var saveRes = SaveMasterlist(new AuditContext(
            "Update Process Item", $"{sheetKey} • {item.Code} {item.Name}",
            $"Now {editedRows.Count} row{(editedRows.Count == 1 ? "" : "s")}", affected));
        if (!saveRes.IsSuccess)
        {
            StatusMessage = $"Save failed: {saveRes.ErrorMessage}";
            return ApplyOutcome.Failed;
        }

        WriteThroughToXlsx();

        StatusMessage = $"Applied {editedRows.Count} row{(editedRows.Count == 1 ? "" : "s")} to {item.Code}.";

        var tab = FindTabFor(item);
        if (tab != null)
        {
            for (int idx = 0; idx < tab.Items.Count; idx++)
            {
                if (ReferenceEquals(tab.Items[idx].Source, item))
                {
                    tab.Items[idx] = new ProcessItemRowViewModel(item);
                    break;
                }
            }
            tab.ItemsView.Refresh();
        }

        // Now that the Masterlist is saved, reconcile the affected models to match.
        if (affected.Count > 0 && sheetKey != null)
            ReportPropagation(_modelService.PropagateProcessItem(SelectedCustomer, sheetKey, item, ResolveMasterlistXlsx()), removed: false);

        RunSyncCheck();
        return ApplyOutcome.Applied;
    }

    private PfmeaTabViewModel? FindTabFor(ProcessItem item)
    {
        var key = SheetKeyFor(item);
        return key == null ? null : TabForKey(key);
    }

    /// <summary>The PFMEA tab VM for a sheet key ("SMT"/"BE"/"Shipping"), or null for an unknown key.</summary>
    private PfmeaTabViewModel? TabForKey(string key) => _tabsByKey.GetValueOrDefault(key);

    private void CreateProcessItem(string sheetKey, ProcessItem item, IReadOnlyList<PfmeaRow> rows)
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;
        if (IsAllCustomersView) { StatusMessage = AllViewReadOnlyMessage; return; }
        if (IsXlsxLockedWarn()) return;

        item.Rows.Clear();
        foreach (var r in rows)
        {
            r.ProcessItemCode = item.Code;
            r.ProcessItemName = item.Name;
            item.Rows.Add(r);
        }

        var sheet = _currentMasterList.Sheets[sheetKey];
        sheet.ProcessItems.Add(item);

        var saveRes = SaveMasterlist(new AuditContext(
            "Create Process Item", $"{sheetKey} • {item.Code} {item.Name}",
            $"Added with {rows.Count} row{(rows.Count == 1 ? "" : "s")}"));
        if (!saveRes.IsSuccess)
        {
            StatusMessage = $"Save failed: {saveRes.ErrorMessage}";
            return;
        }

        WriteThroughToXlsx();

        var tab = TabForKey(sheetKey);
        if (tab != null)
        {
            tab.Items.Add(new ProcessItemRowViewModel(item));
            tab.ItemsView.Refresh();
        }

        StatusMessage = $"Added process item {item.Code}.";
        RunSyncCheck();
    }

    private void DeleteProcessItemFromSheet(ProcessItem item)
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;
        if (IsAllCustomersView) { StatusMessage = AllViewReadOnlyMessage; return; }
        if (IsXlsxLockedWarn()) return;

        PfmeaSheet? sheet = null;
        PfmeaTabViewModel? tab = null;
        string? sheetKey = null;
        foreach (var key in PfmeaSheets.Keys)
        {
            var s = _currentMasterList.Sheets[key];
            if (s.ProcessItems.Contains(item))
            {
                sheet = s;
                sheetKey = key;
                tab = TabForKey(key);
                break;
            }
        }
        if (sheet == null || tab == null || sheetKey == null) return;

        // Impact analysis before removing: per the chosen behaviour, the item is removed from models too.
        var affected = _modelService.FindModelsUsingProcessItem(SelectedCustomer, sheetKey, item.Code);
        if (affected.Count > 0 &&
            !ConfirmModelImpact(affected, $"the process item '{item.Code}' being deleted (it will be removed from them)"))
        {
            return; // user cancelled — abort the delete entirely
        }

        sheet.ProcessItems.Remove(item);

        var saveRes = SaveMasterlist(new AuditContext(
            "Delete Process Item", $"{sheetKey} • {item.Code} {item.Name}",
            affected.Count > 0 ? $"Removed (and from {affected.Count} model(s))" : "Removed", affected));
        if (!saveRes.IsSuccess)
        {
            StatusMessage = $"Save failed: {saveRes.ErrorMessage}";
            return;
        }

        WriteThroughToXlsx();

        if (ReferenceEquals(tab.SelectedItem?.Source, item))
            tab.SelectedItem = null;

        for (int i = 0; i < tab.Items.Count; i++)
        {
            if (ReferenceEquals(tab.Items[i].Source, item))
            {
                tab.Items.RemoveAt(i);
                break;
            }
        }
        tab.ItemsView.Refresh();

        StatusMessage = $"Removed process item {item.Code}.";

        // Remove the same process item from the affected models (chosen behaviour: mirror the Masterlist).
        if (affected.Count > 0)
            ReportPropagation(_modelService.RemoveProcessItemFromModels(SelectedCustomer, sheetKey, item.Code, ResolveMasterlistXlsx()), removed: true);

        RunSyncCheck();
    }

    /// <summary>
    /// Moves a Masterlist process item up (-1) or down (+1) by one position. Per the requested
    /// behaviour, each move confirms with the user then immediately persists JSON + Excel (one move at
    /// a time). Reordering process items does not change any item's rows, so models are not affected.
    /// </summary>
    private void MoveProcessItem(ProcessItem item, int direction)
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;
        if (IsAllCustomersView) { StatusMessage = AllViewReadOnlyMessage; return; }

        var sheetKey = SheetKeyFor(item);
        var tab = FindTabFor(item);
        if (sheetKey == null || tab == null) return;

        var list = _currentMasterList.Sheets[sheetKey].ProcessItems;
        var oldIdx = list.IndexOf(item);
        var newIdx = oldIdx + direction;
        if (oldIdx < 0 || newIdx < 0 || newIdx >= list.Count) return;

        var confirm = MessageBox.Show(
            $"Move process item '{item.Code}' {(direction < 0 ? "up" : "down")} and save to JSON and Excel now?",
            "Move Process Item",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        if (IsXlsxLockedWarn()) return;

        // Reorder the Masterlist sheet and the tab's parallel display list.
        list.RemoveAt(oldIdx);
        list.Insert(newIdx, item);
        for (int i = 0; i < tab.Items.Count; i++)
        {
            if (ReferenceEquals(tab.Items[i].Source, item))
            {
                var target = i + direction;
                if (target >= 0 && target < tab.Items.Count) tab.Items.Move(i, target);
                break;
            }
        }

        var saveRes = SaveMasterlist(new AuditContext(
            "Reorder Process Items", $"{sheetKey} • {item.Code}",
            direction < 0 ? "Moved up" : "Moved down"));
        if (!saveRes.IsSuccess)
        {
            StatusMessage = $"Save failed: {saveRes.ErrorMessage}";
            return;
        }

        WriteThroughToXlsx();

        tab.RefreshMoveCommands();
        StatusMessage = $"Moved process item {item.Code}.";
        RunSyncCheck();
    }

    /// <summary>The sheet key ("SMT"/"BE"/"Shipping") that currently holds the given process item, or null.</summary>
    private string? SheetKeyFor(ProcessItem item)
    {
        if (_currentMasterList == null) return null;
        foreach (var key in PfmeaSheets.Keys)
            if (_currentMasterList.Sheets[key].ProcessItems.Contains(item)) return key;
        return null;
    }

    /// <summary>Shows the model-impact confirmation; returns true if the user chose to continue.</summary>
    private bool ConfirmModelImpact(IReadOnlyList<string> models, string changeDescription)
    {
        var dlg = new ModelImpactDialog(
            $"The following model{(models.Count == 1 ? "" : "s")} will be updated because they use {changeDescription}:",
            models)
        {
            Owner = Application.Current?.MainWindow
        };
        return dlg.ShowDialog() == true;
    }

    /// <summary>Lock-file path for the current customer's Masterlist edit lock, or null when no customer is loaded.</summary>
    private string? MasterlistLockPath() =>
        (_pathContext.HasRoot && SelectedCustomer != null)
            ? _pathContext.Paths.MasterlistEditLockPath(SelectedCustomer)
            : null;

    /// <summary>Absolute path to the customer's linked Masterlist xlsx (used as the model xlsx template), or empty.</summary>
    private string ResolveMasterlistXlsx()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return string.Empty;
        // G3: merged mode derives the 35-col model template from the single merged workbook
        // (Master_list/Master_excel/Masterlist.xlsx); legacy mode uses the per-customer linked xlsx.
        if (_gateway.IsMigrated)
            return Pfmea.Services.Excel.ModelTemplateBuilder.FromMergedMaster(_pathContext.Ppap);
        var rel = _currentMasterList.Metadata.LinkedXlsxRelativePath;
        return string.IsNullOrWhiteSpace(rel)
            ? string.Empty
            : _pathContext.Paths.ResolveXlsx(SelectedCustomer, rel);
    }

    /// <summary>Reads the Masterlist xlsx header colours, or null when no linked/extant xlsx is present.</summary>
    private IReadOnlyDictionary<string, List<string?>>? ReadMasterlistHeaderColors()
    {
        var xlsx = ResolveMasterlistXlsx();
        if (string.IsNullOrWhiteSpace(xlsx) || !File.Exists(xlsx)) return null;
        var res = _reader.ReadHeaderColors(xlsx);
        return res.IsSuccess ? res.Value : null;
    }

    private void ReportPropagation(ModelSyncSummary summary, bool removed)
    {
        var verb = removed ? "removed from" : "updated in";
        StatusMessage = $"{StatusMessage}  •  {summary.Updated} model{(summary.Updated == 1 ? "" : "s")} {verb}.";
        if (summary.Failures.Count > 0)
        {
            MessageBox.Show(
                "Some models could not be updated:\n\n - " + string.Join("\n - ", summary.Failures) +
                "\n\nIf a model's Excel file is open, close it and apply the change again.",
                "Model Update",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    partial void OnRootFolderChanged(string value)
    {
        LoadRootCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedCustomerChanged(string? value) => RefreshActiveDocument();
    partial void OnSelectedSectionChanged(string value) => RefreshActiveDocument();
    partial void OnSelectedDocTypeChanged(string value) => RefreshActiveDocument();

    partial void OnIsRootLoadedChanged(bool value) => RefreshActiveDocument();

    /// <summary>
    /// Loads PFMEA data only for the Masterlist/PFMEA combination; every other section/doctype
    /// (Models, CP, PF) shows a placeholder and clears the tabs. No data logic for those yet.
    /// </summary>
    private void RefreshActiveDocument()
    {
        SyncCommand.NotifyCanExecuteChanged();
        OpenMasterlistHistoryCommand.NotifyCanExecuteChanged();
        OpenMasterlistViewCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsPfmeaActive));
        OnPropertyChanged(nameof(IsModelsActive));

        if (IsPfmeaActive)
        {
            ShowModels = false;
            ShowPlaceholder = false;
            ShowPfmea = true;
            PlaceholderMessage = string.Empty;
            Read();
            return;
        }

        ShowPfmea = false;
        ClearTabs();
        SyncState = SyncState.NoXlsx;
        MismatchCount = 0;

        if (IsModelsActive)
        {
            ShowPlaceholder = false;
            ShowModels = true;
            PlaceholderMessage = string.Empty;
            ModelsTab.Load(SelectedCustomer!);
            StatusMessage = $"{SelectedCustomer} • Models • {ModelsTab.Models.Count} model{(ModelsTab.Models.Count == 1 ? "" : "s")}";
            return;
        }

        ShowModels = false;
        ModelsTab.ClearAll();

        if (IsAllCustomersView && SelectedSection == "Models" && SelectedDocType == "PFMEA")
        {
            ShowPlaceholder = true;
            PlaceholderMessage = "Models are per-customer — select a specific customer to view its models.";
            StatusMessage = "Models • select a specific customer";
            return;
        }

        if (!IsRootLoaded || SelectedCustomer == null)
        {
            ShowPlaceholder = false;
            PlaceholderMessage = string.Empty;
            return;
        }

        ShowPlaceholder = true;
        PlaceholderMessage = $"{SelectedSection} / {SelectedDocType} is not yet available.";
        StatusMessage = $"{SelectedCustomer} • {SelectedSection} / {SelectedDocType} • not yet available";
    }

    private void BrowseRoot()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Pick PPAP root folder",
            InitialDirectory = Directory.Exists(RootFolder) ? RootFolder : null
        };
        if (dlg.ShowDialog() == true)
        {
            RootFolder = dlg.FolderName;
        }
    }

    private void LoadRoot()
    {
        if (string.IsNullOrWhiteSpace(RootFolder)) return;

        var result = _scanner.Scan(RootFolder);
        if (!result.IsSuccess)
        {
            StatusMessage = $"Failed to load root: {result.ErrorMessage}";
            return;
        }

        _pathContext.SetRoot(RootFolder);
        _settings.LastRootFolder = RootFolder;
        _settings.Save();

        Customers.Clear();
        // Read-only "ALL" view (every customer's rows) sits at the TOP of the selector whenever there is a
        // whole-masterlist source to populate it: the merged store, or the merged Masterlist.xlsx workbook.
        if (_gateway.IsMigrated || _excelMasterlist.Exists(RootFolder)) Customers.Add(AllCustomers);
        // When the merged Masterlist.xlsx is present, the customer identities live in its "Tag" column
        // (M/M1/S1/SIX), not in per-customer folders — list those. Otherwise keep the folder scan.
        if (_excelMasterlist.Exists(RootFolder))
        {
            var tagsRes = _excelMasterlist.ReadTags(RootFolder);
            if (tagsRes.IsSuccess)
                foreach (var t in tagsRes.Value!) Customers.Add(t);
            else
                foreach (var c in result.Value!) Customers.Add(c);
        }
        else
        {
            foreach (var c in result.Value!) Customers.Add(c);
        }
        // Clear the selection before flipping IsRootLoaded so the change-handlers don't try to
        // read a stale customer against the freshly-set root.
        SelectedCustomer = null;
        IsRootLoaded = true;
        ClearTabs();
        StatusMessage = $"Root loaded. {Customers.Count} customer{(Customers.Count == 1 ? "" : "s")} found.";
    }

    private void Read()
    {
        if (SelectedCustomer == null) return;
        if (IsAllCustomersView) { ReadAllCustomers(); return; }

        IsBusy = true;
        try
        {
            PfmeaMasterList masterList;
            // Merged layout: the global store always exists, so LoadForCustomer returns a (possibly empty)
            // projection — never CreateEmpty (which would clobber the shared store). Legacy layout: load if the
            // per-customer JSON exists, else create it (unchanged behaviour).
            if (_gateway.IsMigrated || _gateway.Exists(SelectedCustomer))
            {
                var loadRes = _gateway.LoadForCustomer(SelectedCustomer);
                if (!loadRes.IsSuccess)
                {
                    StatusMessage = $"Load failed: {loadRes.ErrorMessage}";
                    return;
                }
                masterList = loadRes.Value!;
            }
            else if (_excelMasterlist.Exists(RootFolder))
            {
                // Seed-once: build this customer's masterlist from the merged Masterlist.xlsx (Tag = customer)
                // and persist it as the per-customer JSON. After this the JSON is authoritative; the workbook
                // is only re-read for a customer that still has no JSON. No merged mode / migration.
                var seedRes = _excelMasterlist.LoadForTag(RootFolder, SelectedCustomer);
                if (!seedRes.IsSuccess)
                {
                    StatusMessage = $"Excel load failed: {seedRes.ErrorMessage}";
                    return;
                }
                var saveRes = _repo.Save(seedRes.Value!);
                if (!saveRes.IsSuccess)
                {
                    StatusMessage = $"Seed save failed: {saveRes.ErrorMessage}";
                    return;
                }
                masterList = seedRes.Value!;
            }
            else
            {
                var createRes = _repo.CreateEmpty(SelectedCustomer);
                if (!createRes.IsSuccess)
                {
                    StatusMessage = $"Create empty JSON failed: {createRes.ErrorMessage}";
                    return;
                }
                masterList = createRes.Value!;
            }

            var link = masterList.Metadata.LinkedXlsxRelativePath;
            if (!string.IsNullOrWhiteSpace(link))
            {
                if (masterList.IsEmpty())
                {
                    // Sheets are empty, so a full import from the workbook cannot lose JSON row data.
                    var importRes = AutoImportFromXlsx(SelectedCustomer, link!);
                    if (importRes != null) masterList = importRes;
                }
                else if ((masterList.Cover?.Fields.Count ?? 0) == 0)
                {
                    // Sheets already hold data but the cover is missing (e.g. JSON written before the
                    // cover schema existed). Import ONLY the cover so we never overwrite JSON rows with
                    // a possibly-stale workbook.
                    var coverImported = ImportCoverOnly(SelectedCustomer, link!, masterList);
                    if (coverImported != null) masterList = coverImported;
                }
            }

            BindMasterList(masterList);
            RunSyncCheck();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Read failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Read-only "All customers" view: loads the FULL merged masterlist (every customer's rows,
    /// distinguished by the Customer column) and binds it to the tabs. No auto-import and no per-customer sync
    /// (both are per-customer concepts); editing is blocked (the persist methods + write-back guard refuse it).</summary>
    private void ReadAllCustomers()
    {
        IsBusy = true;
        try
        {
            if (_gateway.IsMigrated)
            {
                BindMasterList(_mergedStore.LoadAll());
            }
            else
            {
                // Legacy / Excel-seed mode: load EVERY row straight from the merged Masterlist.xlsx (no tag filter).
                var allRes = _excelMasterlist.LoadAll(RootFolder);
                if (!allRes.IsSuccess)
                {
                    StatusMessage = $"All-customers load failed: {allRes.ErrorMessage}";
                    return;
                }
                BindMasterList(allRes.Value!);
            }
            SyncState = SyncState.NoXlsx;
            MismatchCount = 0;
            var total = SmtTab.Items.Count + BeTab.Items.Count + ShippingTab.Items.Count;
            StatusMessage = $"All customers • read-only • {total} process item{(total == 1 ? "" : "s")} (select a customer to edit)";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Read failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private PfmeaMasterList? AutoImportFromXlsx(string customer, string xlsxRelativePath)
    {
        var decision = new SyncDecision(xlsxRelativePath, SyncDirection.UseExcel);
        var applyRes = _sync.Apply(customer, new[] { decision });
        if (!applyRes.IsSuccess)
        {
            StatusMessage = $"Auto-import from xlsx failed: {applyRes.ErrorMessage}";
            return null;
        }
        var reloadRes = _gateway.LoadForCustomer(customer);
        return reloadRes.IsSuccess ? reloadRes.Value : null;
    }

    /// <summary>
    /// Reads only the Cover from the linked workbook and merges it into <paramref name="current"/>,
    /// leaving the JSON sheet rows untouched, then persists. Used when the JSON has rows but no cover
    /// so the cover can populate without a full re-import overwriting the rows. Returns the updated
    /// master list on success, or null when there is nothing to import / the save failed.
    /// </summary>
    private PfmeaMasterList? ImportCoverOnly(string customer, string xlsxRelativePath, PfmeaMasterList current)
    {
        var xlsxPath = _pathContext.Paths.ResolveXlsx(customer, xlsxRelativePath);
        if (!File.Exists(xlsxPath)) return null;

        var readRes = _reader.Read(xlsxPath, customer);
        if (!readRes.IsSuccess) return null;

        var freshCover = readRes.Value!.Cover;
        if ((freshCover?.Fields.Count ?? 0) == 0) return null; // workbook has no cover to import

        current.Cover = freshCover;
        var saveRes = _gateway.SaveForCustomer(current);
        if (!saveRes.IsSuccess)
        {
            StatusMessage = $"Cover import failed: {saveRes.ErrorMessage}";
            return null;
        }
        return current;
    }

    private void RunSyncCheck()
    {
        if (SelectedCustomer == null) return;
        var res = _sync.BuildReport(SelectedCustomer);
        if (!res.IsSuccess)
        {
            StatusMessage = $"Sync check failed: {res.ErrorMessage}";
            return;
        }
        SyncState = res.Value!.State;
        MismatchCount = res.Value!.TotalMismatches;

        var stateLabel = SyncState switch
        {
            SyncState.InSync  => "in sync",
            SyncState.Empty   => "empty",
            SyncState.Drifted => $"{MismatchCount} change{(MismatchCount == 1 ? "" : "s")}",
            SyncState.NoXlsx  => "no xlsx linked",
            _ => "unknown"
        };

        var totalItems = SmtTab.Items.Count + BeTab.Items.Count + ShippingTab.Items.Count;
        StatusMessage = $"{SelectedCustomer} • {stateLabel} • {totalItems} process item{(totalItems == 1 ? "" : "s")}";

        // Baseline the xlsx write time so the 10s poll only re-diffs on genuine EXTERNAL edits
        // (in-app writes go through here and won't re-trigger themselves).
        RecordMasterlistXlsxWrite();
    }

    private void OpenMasterlistHistory()
    {
        if (SelectedCustomer == null) return;
        var customer = SelectedCustomer;
        var headerColors = ReadMasterlistHeaderColors();

        // Merged layout: one global revision history (whole-merged snapshots), rendered per-customer for the
        // window; restore reverts ALL customers. Legacy layout: the per-customer history (unchanged).
        IReadOnlyList<RevisionInfo> revs;
        Func<int, PfmeaMasterList?> load;
        Func<int, bool> restore;
        if (_gateway.IsMigrated)
        {
            revs = _history.ListMergedMasterlistRevisions();
            load = n => _history.LoadMergedRevisionForView(n, customer);
            restore = n => RestoreMergedMasterlistRevisionUi(customer, n);
        }
        else
        {
            revs = _history.ListMasterlistRevisions(customer);
            load = n => _history.LoadMasterlistRevision(customer, n);
            restore = n => RestoreMasterlistRevision(customer, n);
        }

        var ctx = new RevisionHistoryContext
        {
            Title = "Masterlist",
            HeaderColors = headerColors,
            View = n => Pfmea.App.Views.RevisionWindows.View(n, "Masterlist", headerColors, load),
            Compare = (a, b) => Pfmea.App.Views.RevisionWindows.Compare(a, b, headerColors, load),
            Restore = restore,
        };

        var vm = new RevisionHistoryViewModel(ctx, revs);
        Pfmea.App.Views.RevisionWindows.OpenHistory(vm);
    }

    /// <summary>
    /// Merged-layout masterlist restore: reverts the WHOLE merged masterlist (all customers) to a revision and
    /// propagates the per-customer changes into each customer's models. Pre-merge (single-customer, untagged)
    /// revisions are view-only and rejected. All confirmation happens before any write (Cancel is clean).
    /// Returns true when a restore happened (so the history window closes).
    /// </summary>
    private bool RestoreMergedMasterlistRevisionUi(string customer, int number)
    {
        var env = _history.LoadMergedRevisionEnvelope(number);
        if (env != null && env.PreMerge)
        {
            MessageBox.Show(
                $"Rev {number:000000} pre-dates the customer merge and is view-only — it cannot be restored into the merged masterlist.",
                "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var confirm = MessageBox.Show(
            $"Restore the MERGED masterlist to Rev {number:000000}?\n\n" +
            "This reverts ALL customers' masterlist data and records a new revision.\n" +
            "Models that use changed process items will be updated to match.",
            "Restore Revision", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return false;

        var target = _history.LoadMergedSnapshot(number);
        if (target == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded as a merged snapshot.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        // Per-customer diffs (pre-restore projection vs the target snapshot projection) → affected models, ALL
        // customers. Computed before any write so the impact confirmation + Cancel stay clean.
        var customers = _mergedStore.Customers();
        var diffByCustomer = new Dictionary<string, MasterlistDiff>(StringComparer.OrdinalIgnoreCase);
        var affected = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in customers)
        {
            var preRes = _gateway.LoadForCustomer(c);
            if (!preRes.IsSuccess || preRes.Value == null) continue;
            var d = MasterlistRevisionDiff.Compute(preRes.Value, _mergedStore.ProjectSnapshot(target, c));
            diffByCustomer[c] = d;
            foreach (var ch in d.Changed)
                foreach (var m in _modelService.FindModelsUsingProcessItem(c, ch.Sheet, ch.TargetItem.Code))
                    affected.Add($"{c} / {m}");
            foreach (var rm in d.Removed)
                foreach (var m in _modelService.FindModelsUsingProcessItem(c, rm.Sheet, rm.Code))
                    affected.Add($"{c} / {m}");
        }

        if (affected.Count > 0 &&
            !ConfirmModelImpact(affected.ToList(),
                $"the merged masterlist being restored to Rev {number:000000} (they will be updated to match)"))
            return false;

        if (IsXlsxLockedWarn()) return false;

        var res = _history.RestoreMergedMasterlistRevision(number, Environment.UserName);
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Restore failed.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (!res.Value!.Changed)
        {
            MessageBox.Show("This is already the current merged masterlist.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        // Reload the active customer's view + refresh the merged workbook.
        var reload = _gateway.LoadForCustomer(customer);
        if (reload.IsSuccess) BindMasterList(reload.Value!);
        WriteThroughToXlsx();

        // Propagate per customer into their models (the live store now equals the target snapshot).
        int updated = 0;
        var failures = new List<string>();
        foreach (var c in customers)
        {
            if (!diffByCustomer.TryGetValue(c, out var d)) continue;
            // G3: merged mode uses the 35-col template derived from the single merged workbook; legacy uses per-customer.
            var tmpl = _gateway.IsMigrated
                ? Pfmea.Services.Excel.ModelTemplateBuilder.FromMergedMaster(_pathContext.Ppap)
                : (_pathContext.Paths.FindLinkedXlsx(c) ?? string.Empty);
            foreach (var ch in d.Changed)
            {
                var s = _modelService.PropagateProcessItem(c, ch.Sheet, ch.TargetItem, tmpl);
                updated += s.Updated; failures.AddRange(s.Failures);
            }
            foreach (var rm in d.Removed)
            {
                var s = _modelService.RemoveProcessItemFromModels(c, rm.Sheet, rm.Code, tmpl);
                updated += s.Updated; failures.AddRange(s.Failures);
            }
        }

        RunSyncCheck();
        StatusMessage =
            $"Restored merged masterlist to Rev {number:000000} (saved as Rev {res.Value.NewRevisionNumber:000000}); updated {updated} model(s).";
        if (failures.Count > 0)
            MessageBox.Show(
                "Some models could not be updated:\n\n - " + string.Join("\n - ", failures) +
                "\n\nIf a model's Excel file is open, close it and reconcile it from the Models page.",
                "Model Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    /// <summary>
    /// Restores the Masterlist to an earlier revision, then reverts impacted models to match (reusing the
    /// edit-propagation path). All confirmation — including the model-impact dialog — happens before any
    /// write, so Cancel is always clean. Returns true when a restore happened (so the history window closes).
    /// </summary>
    private bool RestoreMasterlistRevision(string customer, int number)
    {
        var confirm = MessageBox.Show(
            $"Restore the Masterlist to Rev {number:000}?\n\n" +
            "This overwrites the current Masterlist data and records a new revision.\n" +
            "Models that use changed process items will be updated to match.",
            "Restore Revision",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return false;

        var target = _history.LoadMasterlistRevision(customer, number);
        if (target == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        // Work out which models the restore would touch (before writing anything) and confirm.
        var diff = _currentMasterList != null
            ? MasterlistRevisionDiff.Compute(_currentMasterList, target)
            : new MasterlistDiff(Array.Empty<MasterlistChangedItem>(), Array.Empty<MasterlistItemRef>(), Array.Empty<MasterlistItemRef>());

        var affected = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ch in diff.Changed)
            foreach (var m in _modelService.FindModelsUsingProcessItem(customer, ch.Sheet, ch.TargetItem.Code))
                affected.Add(m);
        foreach (var rm in diff.Removed)
            foreach (var m in _modelService.FindModelsUsingProcessItem(customer, rm.Sheet, rm.Code))
                affected.Add(m);

        if (affected.Count > 0 &&
            !ConfirmModelImpact(affected.ToList(),
                $"the Masterlist being restored to Rev {number:000} (they will be updated to match)"))
            return false;

        if (IsXlsxLockedWarn()) return false;

        var res = _history.RestoreMasterlistRevision(customer, number, Environment.UserName);
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Restore failed.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (!res.Value!.Changed)
        {
            MessageBox.Show("This is already the latest revision.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var reload = _gateway.LoadForCustomer(customer);
        if (!reload.IsSuccess)
        {
            MessageBox.Show(
                $"The Masterlist was restored on disk, but reloading it failed: {reload.ErrorMessage}\n\n" +
                "Reopen the customer to refresh the view.",
                "Restore Revision", MessageBoxButton.OK, MessageBoxImage.Warning);
            RunSyncCheck();
            return true;
        }
        BindMasterList(reload.Value!);

        var xlsxRel = _currentMasterList?.Metadata.LinkedXlsxRelativePath;
        if (!string.IsNullOrWhiteSpace(xlsxRel))
        {
            var xlsxPath = _pathContext.Paths.ResolveXlsx(customer, xlsxRel);
            if (File.Exists(xlsxPath))
            {
                var writeRes = _writer.Write(_currentMasterList!, xlsxPath);
                if (!writeRes.IsSuccess)
                    StatusMessage = $"Excel update failed: {writeRes.ErrorMessage}";
            }
        }

        // Propagate the restored content into the affected models (now that the live Masterlist == target).
        var masterlistXlsx = ResolveMasterlistXlsx();
        int updated = 0;
        var failures = new List<string>();
        foreach (var ch in diff.Changed)
        {
            var summary = _modelService.PropagateProcessItem(customer, ch.Sheet, ch.TargetItem, masterlistXlsx);
            updated += summary.Updated;
            failures.AddRange(summary.Failures);
        }
        foreach (var rm in diff.Removed)
        {
            var summary = _modelService.RemoveProcessItemFromModels(customer, rm.Sheet, rm.Code, masterlistXlsx);
            updated += summary.Updated;
            failures.AddRange(summary.Failures);
        }

        RunSyncCheck();
        StatusMessage =
            $"Restored Masterlist to Rev {number:000} (saved as Rev {res.Value.NewRevisionNumber:000}); updated {updated} model(s).";
        if (diff.Added.Count > 0)
            StatusMessage += $"  Re-added to the Masterlist (not added to models): {string.Join(", ", diff.Added.Select(a => a.Code))}.";
        if (failures.Count > 0)
            MessageBox.Show(
                "Some models could not be updated:\n\n - " + string.Join("\n - ", failures) +
                "\n\nIf a model's Excel file is open, close it and reconcile it from the Models page.",
                "Model Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        return true;
    }

    /// <summary>Opens the whole Masterlist read-only (Cover + every sheet's process items and rows),
    /// reusing the same window as the models' View since a Masterlist is a PfmeaMasterList.</summary>
    private void OpenMasterlistView()
    {
        if (_currentMasterList == null || SelectedCustomer == null) return;

        var headerColors = ReadMasterlistHeaderColors();

        // Masterlist View loads ALL customers' rows once, then filters in memory by ProcessItem.Customer.
        var fullMasterList = _mergedStore.LoadAll();
        var filterCustomers = new[] { AllCustomers, "M", "M1", "S1", "SIX" };

        var vm = new ModelViewViewModel(
            "Masterlist (read-only)", fullMasterList, headerColors,
            filterCustomers, SelectedCustomer);
        new Pfmea.App.Views.ModelViewWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }

    private void OpenSync()
    {
        if (SelectedCustomer == null) return;

        var reportRes = _sync.BuildReport(SelectedCustomer);
        if (!reportRes.IsSuccess)
        {
            StatusMessage = $"Sync failed: {reportRes.ErrorMessage}";
            return;
        }
        var report = reportRes.Value!;

        if (!report.HasMismatches)
        {
            StatusMessage = $"{SelectedCustomer} is in sync.";
            MessageBox.Show(
                $"{SelectedCustomer} is fully in sync — JSON and Excel match.\n\nNothing to apply.",
                "In sync",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var loadRes = _gateway.LoadForCustomer(SelectedCustomer);
        var defaultUseExcel = !loadRes.IsSuccess || loadRes.Value!.IsEmpty();

        var dlgVm = new SyncReportDialogViewModel(report, defaultUseExcel);
        var dlg = new SyncReportDialog
        {
            DataContext = dlgVm,
            Owner = Application.Current.MainWindow
        };
        dlgVm.OnRequestClose += dlg.Close;
        dlg.ShowDialog();

        if (dlgVm.DialogResult == true)
        {
            var decisions = dlgVm.Decisions;
            var useJsonCount  = decisions.Count(d => d.Direction == SyncDirection.UseJson);
            var useExcelCount = decisions.Count(d => d.Direction == SyncDirection.UseExcel);
            var skipCount     = decisions.Count(d => d.Direction == SyncDirection.Skip);

            if (useJsonCount == 0 && useExcelCount == 0)
            {
                MessageBox.Show(
                    "No direction was selected for any file — nothing was applied.\n\n" +
                    "Pick \"Use Excel → JSON\" or \"Use JSON → Excel\" on each file before confirming.",
                    "Sync skipped",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                StatusMessage = $"{SelectedCustomer} • sync cancelled (all files skipped).";
                return;
            }

            var applyRes = _sync.Apply(SelectedCustomer, decisions);
            if (!applyRes.IsSuccess)
            {
                var msg = applyRes.ErrorMessage ?? "Unknown error";
                StatusMessage = $"Apply failed: {msg}";
                MessageBox.Show(
                    $"Sync apply failed:\n\n{msg}\n\n" +
                    "If the xlsx is open in Excel, close it and try again.",
                    "Sync failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            var reload = _gateway.LoadForCustomer(SelectedCustomer);
            if (reload.IsSuccess) BindMasterList(reload.Value!);
            RunSyncCheck();

            MessageBox.Show(
                $"Sync applied for {SelectedCustomer}:\n" +
                $"  • Wrote JSON → xlsx: {useJsonCount} file(s)\n" +
                $"  • Imported xlsx → JSON: {useExcelCount} file(s)\n" +
                $"  • Skipped: {skipCount} file(s)",
                "Sync complete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void BindMasterList(PfmeaMasterList ml)
    {
        _currentMasterList = ml;
        CoverTab.Load(ml.Cover);
        SmtTab.Load(ml.Sheets["SMT"]);
        BeTab.Load(ml.Sheets["BE"]);
        ShippingTab.Load(ml.Sheets["Shipping"]);
        LoadHeaderColors(ml);
        RecordLoadedJsonStamp(); // the cache now reflects this on-disk JSON version
    }

    private void LoadHeaderColors(PfmeaMasterList ml)
    {
        SmtTab.HeaderColors = null;
        BeTab.HeaderColors = null;
        ShippingTab.HeaderColors = null;

        if (SelectedCustomer == null) return;

        // Prefer the per-customer linked xlsx (legacy mode). When there is none — the Excel-seed /
        // single-file merged mode has no per-customer LinkedXlsxRelativePath — fall back to the merged
        // workbook's header colours (the same source the Masterlist View uses) so the per-item View /
        // Details dialogs keep their Excel header colours + click-a-header colour-group filtering.
        IReadOnlyDictionary<string, List<string?>>? colors = null;

        var xlsxRel = ml.Metadata.LinkedXlsxRelativePath;
        if (!string.IsNullOrWhiteSpace(xlsxRel))
        {
            var xlsxPath = _pathContext.Paths.ResolveXlsx(SelectedCustomer, xlsxRel);
            if (File.Exists(xlsxPath))
            {
                var res = _reader.ReadHeaderColors(xlsxPath);
                if (res.IsSuccess) colors = res.Value;
            }
        }

        colors ??= ReadMasterlistHeaderColors();
        if (colors == null) return;

        if (colors.TryGetValue("SMT", out var smt))           SmtTab.HeaderColors = smt;
        if (colors.TryGetValue("BE", out var be))             BeTab.HeaderColors = be;
        if (colors.TryGetValue("Shipping", out var shipping)) ShippingTab.HeaderColors = shipping;
    }

    private void ClearTabs()
    {
        _currentMasterList = null;
        _loadedJsonWriteUtc = null;
        _stalePromptedForWriteUtc = null;
        CoverTab.Clear();
        SmtTab.Clear();
        BeTab.Clear();
        ShippingTab.Clear();
        SmtTab.HeaderColors = null;
        BeTab.HeaderColors = null;
        ShippingTab.HeaderColors = null;
    }
}
