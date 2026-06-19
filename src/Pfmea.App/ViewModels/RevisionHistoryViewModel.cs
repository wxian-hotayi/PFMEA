using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.Services.Revisions;

namespace Pfmea.App.ViewModels;

/// <summary>
/// Drives the Revision History window for either the Masterlist or a single model. A segmented toggle
/// chooses Compare (default) or Restore; Compare needs exactly two ticks, Restore exactly one, and the
/// remaining rows dim once the cap is reached. View acts on the cursor row (last clicked). All rules
/// live in the tested <see cref="RevisionSelectionState"/>; window-opening and the restore flow are
/// delegated to the host via <see cref="RevisionHistoryContext"/>.
/// </summary>
public partial class RevisionHistoryViewModel : ObservableObject
{
    private readonly IReadOnlyList<RevisionInfo> _all;
    private readonly DateTimeOffset _now;
    private readonly RevisionHistoryContext _ctx;
    private readonly RevisionSelectionState _selection = new();

    public string Title => _ctx.Title;
    public bool RestoreEnabled => _ctx.CanRestore;
    public ObservableCollection<RevisionRowItem> Revisions { get; } = new();

    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    [ObservableProperty] private bool _isCompareMode = true;

    /// <summary>Raised after a successful restore so the window can close.</summary>
    public event Action? CloseRequested;

    public IRelayCommand CompareCommand { get; }
    public IRelayCommand RestoreCommand { get; }
    public IRelayCommand ViewCommand { get; }

    public RevisionHistoryViewModel(RevisionHistoryContext context, IReadOnlyList<RevisionInfo> revisions)
    {
        _ctx = context;
        _all = revisions;
        _now = DateTimeOffset.Now;
        CompareCommand = new RelayCommand(DoCompare, () => _selection.CanCompare);
        RestoreCommand = new RelayCommand(DoRestore, () => _selection.CanRestore);
        ViewCommand    = new RelayCommand(DoView,    () => _selection.CanView);
        ApplyFilter();
    }

    partial void OnDateFromChanged(DateTime? value) => ApplyFilter();
    partial void OnDateToChanged(DateTime? value) => ApplyFilter();

    public void SetCompareMode()
    {
        _selection.SetMode(RevisionMode.Compare);
        IsCompareMode = true;
        RefreshSelectionVisuals();
    }

    public void SetRestoreMode()
    {
        if (!_ctx.CanRestore) return;
        _selection.SetMode(RevisionMode.Restore);
        IsCompareMode = false;
        RefreshSelectionVisuals();
    }

    /// <summary>Called from the grid's tick checkbox click.</summary>
    public void RequestToggle(RevisionRowItem item)
    {
        _selection.Toggle(item.Number);
        RefreshSelectionVisuals();
    }

    /// <summary>Called from the grid's row selection (the cursor ">" row).</summary>
    public void SetCursor(int? number)
    {
        _selection.SetCursor(number);
        foreach (var r in Revisions) r.IsCursor = r.Number == number;
        ViewCommand.NotifyCanExecuteChanged();
    }

    private void RefreshSelectionVisuals()
    {
        foreach (var r in Revisions)
        {
            r.SyncTicked(_selection.IsTicked(r.Number));
            r.IsSelectable = _selection.IsSelectable(r.Number);
        }
        CompareCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
    }

    private void ApplyFilter()
    {
        var built = RevisionProjection.Build(_all, DateFrom, DateTo, _now);
        var visible = built.Select(b => b.Number).ToHashSet();

        // Drop any ticked/cursor selection that the date filter now hides, so the caps stay consistent.
        foreach (var n in _selection.Selected.Where(n => !visible.Contains(n)).ToList())
            _selection.Toggle(n);
        if (_selection.Cursor is int c && !visible.Contains(c))
            _selection.SetCursor(null);

        Revisions.Clear();
        foreach (var row in built)
        {
            Revisions.Add(new RevisionRowItem(row)
            {
                IsTicked = _selection.IsTicked(row.Number),
                IsSelectable = _selection.IsSelectable(row.Number),
                IsCursor = _selection.Cursor == row.Number,
            });
        }

        CompareCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        ViewCommand.NotifyCanExecuteChanged();
    }

    private void DoCompare()
    {
        // Selected is newest-first, so sel[0] (newer) becomes the left side and sel[1] (older) the right.
        var sel = _selection.Selected;
        if (sel.Count == 2) _ctx.Compare(sel[0], sel[1]);
    }

    private void DoView()
    {
        if (_selection.Cursor is int n) _ctx.View(n);
    }

    private void DoRestore()
    {
        if (_ctx.Restore == null) return;
        var sel = _selection.Selected;
        if (sel.Count != 1) return;
        if (_ctx.Restore(sel[0])) CloseRequested?.Invoke();
    }
}
