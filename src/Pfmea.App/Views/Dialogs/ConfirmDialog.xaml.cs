using System.Windows;

namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// A themed yes/no confirm dialog with a green primary action button (white text). Used for the
/// model rebuild prompt where the default MessageBox's "OK" wording was confusing.
/// </summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmText)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>Shows the dialog modally; returns true when the user clicks the confirm button.</summary>
    public static bool Show(Window? owner, string title, string message, string confirmText)
    {
        var dlg = new ConfirmDialog(title, message, confirmText) { Owner = owner };
        return dlg.ShowDialog() == true;
    }
}
