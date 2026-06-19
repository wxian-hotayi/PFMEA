using System.Linq;
using System.Windows;

namespace Pfmea.App.Views.Dialogs;

public partial class AddProcessItemDialog : Window
{
    private readonly IReadOnlyList<(string Code, string Name)> _existing;

    public string ResultName { get; private set; } = string.Empty;
    public string ResultCode { get; private set; } = string.Empty;

    public AddProcessItemDialog(IReadOnlyList<(string Code, string Name)> existing, string sourceLabel)
    {
        InitializeComponent();
        _existing = existing;

        HeaderTabLabel.Text = sourceLabel.ToUpperInvariant();

        Loaded += (_, _) =>
        {
            NameInput.Focus();
            NameInput.SelectAll();
        };
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        var name = NameInput.Text.Trim();
        var code = CodeInput.Text.Trim();

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(code))
        {
            MessageBox.Show(
                "Both Process Item and Code are required.",
                "Validation",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        bool Eq(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        if (_existing.Any(x => Eq(x.Name, name) && Eq(x.Code, code)))
        {
            MessageBox.Show(
                $"The process item '{name}' with code '{code}' already exists.\n\n" +
                "Duplicate entries are not allowed.",
                "Duplicate Entry",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (_existing.Any(x => Eq(x.Code, code)))
        {
            MessageBox.Show(
                $"The code '{code}' is already used by another process item.\n\n" +
                "Codes must be unique.",
                "Duplicate Code",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        ResultName = name;
        ResultCode = code;
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
