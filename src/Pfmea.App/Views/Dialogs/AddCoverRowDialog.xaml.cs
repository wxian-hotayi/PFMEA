using System.Windows;

namespace Pfmea.App.Views.Dialogs;

public partial class AddCoverRowDialog : Window
{
    public AddCoverRowDialog()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            TitleInput.Focus();
            TitleInput.SelectAll();
        };
    }
}
