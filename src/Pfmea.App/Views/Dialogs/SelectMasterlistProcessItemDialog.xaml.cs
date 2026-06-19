using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pfmea.App.ViewModels;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views.Dialogs;

public partial class SelectMasterlistProcessItemDialog : Window
{
    private readonly string _sourceLabel;
    private readonly IReadOnlyList<string?>? _sheetHeaderColors;

    public ProcessItem? SelectedProcessItem { get; private set; }

    public SelectMasterlistProcessItemDialog(
        IReadOnlyList<ProcessItem> available, string sourceLabel,
        IReadOnlyList<string?>? sheetHeaderColors = null)
    {
        InitializeComponent();
        _sourceLabel = sourceLabel;
        _sheetHeaderColors = sheetHeaderColors;
        HeaderTabLabel.Text = sourceLabel.ToUpperInvariant();

        var rows = available.Select(p => new ProcessItemRowViewModel(p)).ToList();
        ItemsGrid.ItemsSource = rows;

        HeaderHint.Text = rows.Count == 0
            ? "No process items are available in the Masterlist for this sheet."
            : "Select one process item, then View its rows or choose which rows to include.";
    }

    private void OnViewClick(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is not ProcessItemRowViewModel vm)
        {
            MessageBox.Show("Please select a process item to view.", "View Process Item",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        // Owned by this dialog, so closing the read-only view returns here, not all the way back.
        var dlg = new ProcessItemViewDialog(vm.Source, _sourceLabel, _sheetHeaderColors) { Owner = this };
        dlg.ShowDialog();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => ConfirmSelection();

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindParentRow(e.OriginalSource as DependencyObject) != null)
            ConfirmSelection();
    }

    private void ConfirmSelection()
    {
        if (ItemsGrid.SelectedItem is not ProcessItemRowViewModel vm)
        {
            MessageBox.Show("Please select a process item first.", "Select Process Item",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SelectedProcessItem = vm.Source;
        DialogResult = true;
        Close();
    }

    private static DataGridRow? FindParentRow(DependencyObject? src)
    {
        while (src != null && src is not DataGridRow)
            src = VisualTreeHelper.GetParent(src);
        return src as DataGridRow;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
