using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.App.Views.Dialogs;
using Pfmea.Domain.Models;
using Pfmea.Services.Models;

namespace Pfmea.App.ViewModels;

/// <summary>
/// One process tab (SMT/BE/Shipping) inside the Model Creation window. Shows the draft's process
/// items for this sheet and lets the user add/edit/remove them by picking from the Masterlist.
/// All changes mutate the in-memory draft only.
/// </summary>
public partial class ModelSheetTabViewModel : ObservableObject
{
    public string Title { get; }

    /// <summary>View is offered when creating a new model; hidden when editing an existing one.</summary>
    public bool ShowViewButton { get; }

    private readonly PfmeaSheet _draftSheet;
    private readonly PfmeaSheet _masterlistSheet;
    private readonly IReadOnlyList<string?>? _headerColors;

    public ObservableCollection<ProcessItemRowViewModel> Items { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ViewProcessItemCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditProcessItemCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteProcessItemCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private ProcessItemRowViewModel? _selectedItem;

    /// <summary>The window that owns dialogs opened from this tab (set by the creation window).</summary>
    public Window? Owner { get; set; }

    public ModelSheetTabViewModel(
        string title, PfmeaSheet draftSheet, PfmeaSheet masterlistSheet,
        IReadOnlyList<string?>? headerColors, bool showViewButton)
    {
        Title = title;
        _draftSheet = draftSheet;
        _masterlistSheet = masterlistSheet;
        _headerColors = headerColors;
        ShowViewButton = showViewButton;
        RefreshItems();
    }

    private void RefreshItems()
    {
        Items.Clear();
        foreach (var pi in _draftSheet.ProcessItems)
            Items.Add(new ProcessItemRowViewModel(pi));
    }

    private bool HasSelection() => SelectedItem != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ViewProcessItem()
    {
        if (SelectedItem == null) return;
        var dlg = new ProcessItemViewDialog(SelectedItem.Source, Title, _headerColors) { Owner = Owner };
        dlg.ShowDialog();
    }

    [RelayCommand]
    private void AddProcessItem()
    {
        var alreadyAdded = _draftSheet.ProcessItems
            .Select(p => p.Code)
            .ToHashSet(System.StringComparer.OrdinalIgnoreCase);

        var available = _masterlistSheet.ProcessItems
            .Where(p => !alreadyAdded.Contains(p.Code))
            .ToList();

        var pick = new SelectMasterlistProcessItemDialog(available, Title, _headerColors) { Owner = Owner };
        if (pick.ShowDialog() != true || pick.SelectedProcessItem == null) return;

        var source = pick.SelectedProcessItem;
        var rowsDlg = new SelectModelRowsDialog(source, preselectedSpecialRowIndices: null, Title, _headerColors)
        {
            Owner = Owner
        };
        if (rowsDlg.ShowDialog() != true || rowsDlg.ResultRows == null) return;

        _draftSheet.ProcessItems.Add(new ProcessItem
        {
            Code = source.Code,
            Name = source.Name,
            ExternalReference = source.ExternalReference,
            Rows = rowsDlg.ResultRows,
        });
        RefreshItems();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditProcessItem()
    {
        if (SelectedItem == null) return;
        var draftItem = SelectedItem.Source;

        var source = _masterlistSheet.ProcessItems
            .FirstOrDefault(p => string.Equals(p.Code, draftItem.Code, System.StringComparison.OrdinalIgnoreCase));
        if (source == null)
        {
            MessageBox.Show(
                "The originating Masterlist process item no longer exists, so its rows cannot be re-derived.",
                "Edit Process Item", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // All rows are now mandatory (General/Special classification abolished); no special
        // preselection is needed — the dialog locks all rows as included by default.
        var preselected = new HashSet<int>();

        // Seed the editor in the MODEL's saved row order (rows it already includes first, in that order;
        // any not-yet-included Masterlist rows after). A throwaway copy is reordered for display only — the
        // Masterlist itself is never touched, so row order stays a per-model customization.
        var orderedSource = new ProcessItem
        {
            Code = source.Code,
            Name = source.Name,
            ExternalReference = source.ExternalReference,
            Rows = ModelRowOrdering.OrderMasterRowsByModel(source.Rows, draftItem.Rows),
        };

        var dlg = new SelectModelRowsDialog(orderedSource, preselected, Title, _headerColors) { Owner = Owner };
        if (dlg.ShowDialog() != true || dlg.ResultRows == null) return;

        draftItem.Rows = dlg.ResultRows;
        RefreshItems();
    }

    private bool CanMove(int direction)
    {
        if (SelectedItem == null) return false;
        var idx = Items.IndexOf(SelectedItem);
        var target = idx + direction;
        return idx >= 0 && target >= 0 && target < Items.Count;
    }

    private bool CanMoveUp() => CanMove(-1);
    private bool CanMoveDown() => CanMove(+1);

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveSelected(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveSelected(+1);

    /// <summary>
    /// Reorders the selected process item within the draft (staged in memory). The new order is
    /// persisted when the user saves the model (Save As Model / Update) — this window writes nothing
    /// until then.
    /// </summary>
    private void MoveSelected(int direction)
    {
        if (SelectedItem == null) return;
        var item = SelectedItem.Source;
        var oldIdx = _draftSheet.ProcessItems.IndexOf(item);
        var newIdx = oldIdx + direction;
        if (oldIdx < 0 || newIdx < 0 || newIdx >= _draftSheet.ProcessItems.Count) return;

        _draftSheet.ProcessItems.RemoveAt(oldIdx);
        _draftSheet.ProcessItems.Insert(newIdx, item);
        Items.Move(oldIdx, newIdx); // keeps the moved item selected (selection follows the item)

        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteProcessItem()
    {
        if (SelectedItem == null) return;
        var item = SelectedItem.Source;

        var confirm = MessageBox.Show(
            $"Remove the process item '{item.Code} - {item.Name}' from this model draft?",
            "Confirm Remove Process Item",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return;

        _draftSheet.ProcessItems.Remove(item);
        RefreshItems();
    }
}
