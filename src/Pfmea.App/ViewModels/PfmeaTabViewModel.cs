using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.App.Views.Dialogs;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.App.ViewModels;

public partial class PfmeaTabViewModel : ObservableObject
{
    public string Title { get; }
    public ObservableCollection<ProcessItemRowViewModel> Items { get; } = new();
    public ICollectionView ItemsView { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private string _searchText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ViewCommand))]
    [NotifyCanExecuteChangedFor(nameof(DetailsCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteProcessItemCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private ProcessItemRowViewModel? _selectedItem;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddProcessItemCommand))]
    private bool _isTabLoaded;

    public PfmeaTabViewModel(string title)
    {
        Title = title;
        ItemsView = CollectionViewSource.GetDefaultView(Items);
        ItemsView.Filter = ItemMatches;
    }

    partial void OnSearchTextChanged(string value) => ItemsView.Refresh();

    public void Load(PfmeaSheet sheet)
    {
        Items.Clear();
        foreach (var group in sheet.ProcessItems
                     .GroupBy(p => p.Code ?? string.Empty)
                     .Select(g => g.ToList()))
        {
            Items.Add(new ProcessItemRowViewModel(group));
        }
        ItemsView.Refresh();
        IsTabLoaded = true;
    }

    public void Clear()
    {
        Items.Clear();
        ItemsView.Refresh();
        IsTabLoaded = false;
    }

    private bool HasSelection() => SelectedItem != null;
    private bool CanAddProcessItem() => IsTabLoaded;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void View()
    {
        if (SelectedItem == null) return;
        var dlg = new ProcessItemViewDialog(SelectedItem.Source, Title, HeaderColors)
        {
            Owner = Application.Current?.MainWindow
        };
        dlg.ShowDialog();
    }

    /// <summary>
    /// Raised when the user applies row edits. The host persists JSON + Excel (and propagates to any
    /// affected models) and reports the outcome so the dialog can re-baseline on success, warn on
    /// failure, or stay pending if the user cancelled the model-impact confirmation.
    /// </summary>
    public event Func<ProcessItem, IReadOnlyList<PfmeaRow>, ApplyOutcome>? OnRowsApplied;
    public event Action<ProcessItem>? OnProcessItemDeleted;
    public event Action<ProcessItem, IReadOnlyList<PfmeaRow>>? OnProcessItemCreated;

    /// <summary>
    /// Raised when the user moves the selected process item up (-1) or down (+1). The host confirms,
    /// reorders the Masterlist sheet, and persists JSON + Excel immediately.
    /// </summary>
    public event Action<ProcessItem, int>? OnProcessItemMoved;

    private bool CanMove(int direction)
    {
        // Reordering only makes sense over the full, unfiltered list.
        if (SelectedItem == null || !string.IsNullOrEmpty(SearchText)) return false;
        var idx = Items.IndexOf(SelectedItem);
        var target = idx + direction;
        return idx >= 0 && target >= 0 && target < Items.Count;
    }

    private bool CanMoveUp() => CanMove(-1);
    private bool CanMoveDown() => CanMove(+1);

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp()
    {
        if (SelectedItem != null) OnProcessItemMoved?.Invoke(SelectedItem.Source, -1);
    }

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown()
    {
        if (SelectedItem != null) OnProcessItemMoved?.Invoke(SelectedItem.Source, +1);
    }

    /// <summary>Re-evaluates the move buttons after the host reorders the list (index changed, selection didn't).</summary>
    public void RefreshMoveCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Set by the host VM; returns true when the linked xlsx is currently locked/open.</summary>
    public Func<bool>? IsXlsxLocked { get; set; }

    /// <summary>Set by the host VM; per-column header fill colours read from this sheet's xlsx (Excel column order).</summary>
    public IReadOnlyList<string?>? HeaderColors { get; set; }

    /// <summary>Cross-user edit lock service + lock-file path provider (set by the host VM). When set,
    /// opening Detail takes the masterlist lock; if another user holds it, Detail opens read-only.</summary>
    public IEditLockService? EditLockService { get; set; }
    public Func<string?>? EditLockPathProvider { get; set; }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Details()
    {
        if (SelectedItem == null) return;
        var item = SelectedItem.Source;

        // Take the cross-user masterlist edit lock. If another user holds it, open read-only View.
        IEditLock? editLock = null;
        var lockPath = EditLockPathProvider?.Invoke();
        if (EditLockService != null && lockPath != null)
        {
            editLock = EditLockService.TryAcquire(lockPath);
            if (editLock == null)
            {
                var holder = EditLockService.GetHolder(lockPath);
                MessageBox.Show(
                    $"This masterlist is currently being edited by {holder ?? "another user"}.\n\nOpening read-only.",
                    "Masterlist Locked",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                new ProcessItemViewDialog(item, Title, HeaderColors) { Owner = Application.Current?.MainWindow }.ShowDialog();
                return;
            }
        }

        try
        {
            var dlg = new ProcessItemDetailsDialog(item, Title, isXlsxLocked: IsXlsxLocked, sheetHeaderColors: HeaderColors)
            {
                Owner = Application.Current?.MainWindow
            };
            // Apply Changes persists immediately and keeps the dialog open so the user can keep editing.
            // Returns the host's outcome so the dialog reacts correctly (success / failure / cancelled).
            dlg.ApplyHandler = rows => OnRowsApplied?.Invoke(item, rows) ?? ApplyOutcome.Failed;
            dlg.ShowDialog();

            // After the dialog closes: handle the whole-item-delete path (still close-on-confirm).
            if (dlg.DeleteEntireProcessItem)
                OnProcessItemDeleted?.Invoke(item);
        }
        finally
        {
            editLock?.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(CanAddProcessItem))]
    private void AddProcessItem()
    {
        var existing = new List<(string Code, string Name)>();
        foreach (var i in Items)
            existing.Add((i.Code, i.Name));

        var infoDlg = new AddProcessItemDialog(existing, Title)
        {
            Owner = Application.Current?.MainWindow
        };
        if (infoDlg.ShowDialog() != true) return;

        var newItem = new ProcessItem
        {
            Name = infoDlg.ResultName,
            Code = infoDlg.ResultCode,
        };

        // Mandatory first row — cancelling here aborts creation entirely.
        var rowDlg = new AddPfmeaRowDialog(newItem, Title)
        {
            Owner = Application.Current?.MainWindow
        };
        if (rowDlg.ShowDialog() != true || rowDlg.ResultRow == null) return;
        newItem.Rows.Add(rowDlg.ResultRow);

        // Review + Apply Changes — same flow as adding a row to an existing item.
        var detailsDlg = new ProcessItemDetailsDialog(newItem, Title, isNewItem: true, isXlsxLocked: IsXlsxLocked, sheetHeaderColors: HeaderColors)
        {
            Owner = Application.Current?.MainWindow
        };
        if (detailsDlg.ShowDialog() != true || !detailsDlg.ChangesApplied) return;
        if (detailsDlg.DeleteEntireProcessItem) return; // all rows removed → abort creation

        OnProcessItemCreated?.Invoke(newItem, detailsDlg.EditedRows);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteProcessItem()
    {
        if (SelectedItem == null) return;
        var item = SelectedItem.Source;

        var resp = MessageBox.Show(
            $"Delete the entire process item '{item.Code} - {item.Name}' and all of its rows?\n\n" +
            "This will update JSON and the Excel file.",
            "Confirm Delete Process Item",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (resp != MessageBoxResult.OK) return;

        if (IsXlsxLocked?.Invoke() == true)
        {
            MessageBox.Show(
                "The masterlist Excel file is currently open.\n" +
                "Please close the file before applying changes, then try again.",
                "Excel File Locked",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        OnProcessItemDeleted?.Invoke(item);
    }

    private bool ItemMatches(object obj)
    {
        if (obj is not ProcessItemRowViewModel vm) return false;

        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        var s = SearchText.Trim();
        return (vm.Code != null && vm.Code.Contains(s, StringComparison.OrdinalIgnoreCase))
            || (vm.Name != null && vm.Name.Contains(s, StringComparison.OrdinalIgnoreCase));
    }
}
