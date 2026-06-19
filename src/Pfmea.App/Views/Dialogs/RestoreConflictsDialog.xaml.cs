using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pfmea.Services.Models;

namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// Shown before a model restore when some process items would revert Masterlist-owned content. Lists each
/// conflicting item and its differing rows/columns. Proceed = restore the allowed items and keep the
/// conflicting ones at their current version; Cancel = abort.
/// </summary>
public partial class RestoreConflictsDialog : Window
{
    public RestoreConflictsDialog(string modelName, int revisionNumber, ModelRestorePlan plan)
    {
        InitializeComponent();

        HeadlineText.Text =
            $"Restoring “{modelName}” to Rev {revisionNumber:000} will revert {plan.RevertedItems.Count} " +
            $"process item(s). The {plan.Conflicts.Count} item(s) below changed in the Masterlist since then and " +
            "will be KEPT at their current version (not reverted):";

        foreach (var conflict in plan.Conflicts)
        {
            ConflictsList.Items.Add(new TextBlock
            {
                Text = $"{conflict.Sheet}  •  {conflict.Code}  {conflict.Name}",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 2),
            });

            foreach (var row in conflict.Rows)
            {
                var detail = row.ChangedColumns.Count > 0
                    ? $"{row.Reason} ({string.Join(", ", row.ChangedColumns)})"
                    : row.Reason;
                ConflictsList.Items.Add(new TextBlock
                {
                    Text = $"–  {row.RowLabel}: {detail}",
                    Foreground = (Brush)FindResource("Ink2"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(16, 0, 0, 0),
                });
            }
        }
    }

    private void OnProceedClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
