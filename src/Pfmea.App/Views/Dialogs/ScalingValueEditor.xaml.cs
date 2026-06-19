using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// Editor for a Severity / Occurrence / Detection rating: pick a number 1-10, or switch on
/// "special remark" to enter free text (e.g. "Refer to PE-FM-GEN-001"). Free text is not allowed
/// unless special remark is selected.
/// </summary>
public partial class ScalingValueEditor : UserControl
{
    public ScalingValueEditor()
    {
        InitializeComponent();
        NumberBox.ItemsSource = Enumerable
            .Range(PfmeaColumnSchema.ScalingMin, PfmeaColumnSchema.ScalingMax - PfmeaColumnSchema.ScalingMin + 1)
            .ToList();
    }

    /// <summary>The stored cell value: the chosen number as text, or the special-remark text, or null.</summary>
    public string? Value
    {
        get
        {
            if (SpecialRemark.IsChecked == true)
            {
                var text = RemarkBox.Text;
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
            return NumberBox.SelectedItem?.ToString();
        }
        set
        {
            if (!string.IsNullOrWhiteSpace(value)
                && int.TryParse(value.Trim(), out var n)
                && n >= PfmeaColumnSchema.ScalingMin && n <= PfmeaColumnSchema.ScalingMax)
            {
                SpecialRemark.IsChecked = false;
                NumberBox.SelectedItem = n;
                RemarkBox.Text = string.Empty;
            }
            else if (!string.IsNullOrWhiteSpace(value))
            {
                SpecialRemark.IsChecked = true;
                RemarkBox.Text = value;
                NumberBox.SelectedItem = null;
            }
            else
            {
                SpecialRemark.IsChecked = false;
                NumberBox.SelectedItem = null;
                RemarkBox.Text = string.Empty;
            }
            ApplyMode();
        }
    }

    public void FocusInput()
    {
        if (SpecialRemark.IsChecked == true) RemarkBox.Focus();
        else NumberBox.Focus();
    }

    private void OnSpecialRemarkToggled(object sender, RoutedEventArgs e) => ApplyMode();

    private void ApplyMode()
    {
        var special = SpecialRemark.IsChecked == true;
        RemarkBox.Visibility = special ? Visibility.Visible : Visibility.Collapsed;
        NumberRow.IsEnabled = !special;
    }
}
