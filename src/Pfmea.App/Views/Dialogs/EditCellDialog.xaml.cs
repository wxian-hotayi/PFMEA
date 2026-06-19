using System.Linq;
using System.Windows;

namespace Pfmea.App.Views.Dialogs;

public partial class EditCellDialog : Window
{
    private readonly PfmeaColumnKind _kind;

    public string ResultText { get; private set; } = string.Empty;

    public EditCellDialog(string fieldLabel, string? initialValue, PfmeaColumnKind kind = PfmeaColumnKind.Text)
    {
        InitializeComponent();
        _kind = kind;

        FieldLabel.Text = fieldLabel;

        switch (kind)
        {
            case PfmeaColumnKind.Scaling:
                Input.Visibility = Visibility.Collapsed;
                Scaling.Visibility = Visibility.Visible;
                Scaling.Value = initialValue;
                HelperText.Text = "Pick a rating (1-10), or switch on \"special remark\" to enter text.";
                Loaded += (_, _) => Scaling.FocusInput();
                break;

            default:
                Input.Text = initialValue ?? string.Empty;
                Loaded += (_, _) =>
                {
                    Input.Focus();
                    Input.CaretIndex = Input.Text.Length;
                };
                break;
        }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        ResultText = _kind switch
        {
            PfmeaColumnKind.Scaling => Scaling.Value ?? string.Empty,
            _                       => Input.Text
        };
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
