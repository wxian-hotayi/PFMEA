using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views.Sections;

public partial class CoverTabView : UserControl
{
    public CoverTabView()
    {
        InitializeComponent();
    }

    private void TitleTextBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            tb.Focus();
            tb.SelectAll();
        }
    }

    private void TitleTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox tb &&
            tb.DataContext is CoverFieldViewModel field &&
            DataContext is CoverTabViewModel vm)
        {
            vm.CommitEdit(field);
        }
    }

    private void TitleTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb ||
            tb.DataContext is not CoverFieldViewModel field ||
            DataContext is not CoverTabViewModel vm)
            return;

        if (e.Key == Key.Enter)
        {
            vm.CommitEdit(field);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelEdit(field);
            e.Handled = true;
        }
    }
}
