using System;
using System.Collections.Generic;
using System.Windows;
using Pfmea.App.ViewModels;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views;

/// <summary>Opens the read-only revision windows (single View and side-by-side Compare) from a
/// snapshot loader. Shared by the Masterlist and model history hosts so the window-opening logic
/// is not duplicated.</summary>
internal static class RevisionWindows
{
    /// <summary>Opens the revision-history window (modal, owned by the main window). Shared by the
    /// Masterlist and model history hosts so the open logic is not duplicated.</summary>
    public static void OpenHistory(RevisionHistoryViewModel vm)
    {
        new RevisionHistoryWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }

    public static void View(
        int number, string label,
        IReadOnlyDictionary<string, List<string?>>? headerColors,
        Func<int, PfmeaMasterList?> load)
    {
        var snap = load(number);
        if (snap == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded.", "View Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var vm = new ModelViewViewModel($"{label} — Rev {number:000}", snap, headerColors);
        new ModelViewWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }

    public static void Compare(
        int a, int b,
        IReadOnlyDictionary<string, List<string?>>? headerColors,
        Func<int, PfmeaMasterList?> load)
    {
        var left = load(a);
        var right = load(b);
        if (left == null || right == null)
        {
            MessageBox.Show("One of the revisions could not be loaded.", "Compare Revisions",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var vm = new CompareRevisionsViewModel($"Rev {a:000}", left, $"Rev {b:000}", right, headerColors);
        new CompareRevisionsWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }
}
