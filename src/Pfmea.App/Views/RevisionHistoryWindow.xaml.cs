using System;
using System.Windows;
using System.Windows.Controls;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

/// <summary>Revision History window (Masterlist or one model). The segmented toggle picks Compare
/// (default) or Restore; the tick checkbox is controlled so the per-mode cap is enforced; the row
/// selection drives the ">" cursor that View acts on. From/To are calendar popups (no keyboard entry).</summary>
public partial class RevisionHistoryWindow : Window
{
    public RevisionHistoryWindow(RevisionHistoryViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.CloseRequested += Close;
    }

    private RevisionHistoryViewModel? Vm => DataContext as RevisionHistoryViewModel;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return; // fires during XAML init before DataContext is set
        if (ReferenceEquals(sender, ModeRestore)) Vm.SetRestoreMode();
        else Vm.SetCompareMode();
    }

    private void OnTickClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        // Drive the checkbox purely through its OneWay IsTicked binding — RequestToggle updates the model
        // and the row's SyncTicked re-syncs every checkbox. Do NOT set cb.IsChecked here: assigning the
        // CLR setter would clear the binding, leaving the box stuck checked when the mode toggle unticks it.
        if (sender is CheckBox cb && cb.DataContext is RevisionRowItem item)
            Vm.RequestToggle(item);
    }

    private void OnRowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Vm?.SetCursor((RevGrid.SelectedItem as RevisionRowItem)?.Number);
    }

    private void FromButton_Click(object sender, RoutedEventArgs e) => FromPopup.IsOpen = true;
    private void ToButton_Click(object sender, RoutedEventArgs e) => ToPopup.IsOpen = true;

    private void FromCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && FromCalendar.SelectedDate is DateTime d)
        {
            vm.DateFrom = d.Date;
            FromPopup.IsOpen = false;
        }
    }

    private void ToCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && ToCalendar.SelectedDate is DateTime d)
        {
            vm.DateTo = d.Date;
            ToPopup.IsOpen = false;
        }
    }

    private void ClearFrom_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) { vm.DateFrom = null; FromCalendar.SelectedDate = null; }
    }

    private void ClearTo_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) { vm.DateTo = null; ToCalendar.SelectedDate = null; }
    }
}
