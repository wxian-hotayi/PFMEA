using System.Collections.Generic;
using System.Windows;

namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// Confirmation shown before a Masterlist process-item change is committed, listing the existing
/// models that will be updated as a result. Confirm proceeds; Cancel aborts the whole operation.
/// </summary>
public partial class ModelImpactDialog : Window
{
    public ModelImpactDialog(string headline, IReadOnlyList<string> modelNames)
    {
        InitializeComponent();
        HeadlineText.Text = headline;
        foreach (var name in modelNames) ModelsList.Items.Add(name);
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
