using System.Linq;
using System.Windows;

namespace Pfmea.App.Views.Dialogs;

public partial class AddModelDialog : Window
{
    private readonly IReadOnlyList<string> _existingNames;

    public string ResultName { get; private set; } = string.Empty;

    private static readonly char[] InvalidNameChars =
        System.IO.Path.GetInvalidFileNameChars();

    public AddModelDialog(IReadOnlyList<string> existingNames, string sourceLabel)
    {
        InitializeComponent();
        _existingNames = existingNames;
        HeaderLabel.Text = sourceLabel.ToUpperInvariant();

        Loaded += (_, _) =>
        {
            NameInput.Focus();
            NameInput.SelectAll();
        };
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        var name = NameInput.Text.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            Warn("Model name cannot be empty.");
            return;
        }

        if (name.IndexOfAny(InvalidNameChars) >= 0)
        {
            Warn("Model name contains characters that are not allowed in a file name.");
            return;
        }

        if (_existingNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
        {
            Warn($"A model named '{name}' already exists.\n\nModel names must be unique.");
            return;
        }

        ResultName = name;
        DialogResult = true;
        Close();
    }

    private static void Warn(string message) =>
        MessageBox.Show(message, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();
}
