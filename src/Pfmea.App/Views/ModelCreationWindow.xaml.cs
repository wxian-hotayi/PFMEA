using System.ComponentModel;
using System.Windows;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

public partial class ModelCreationWindow : Window
{
    private readonly ModelCreationViewModel _vm;
    private bool _saved;

    public ModelCreationWindow(ModelCreationViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        _vm.SetOwner(this);
    }

    private void OnSaveAsModelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.SaveAsModel())
        {
            _saved = true;
            DialogResult = true;
            Close();
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_saved && _vm.HasDraftContent())
        {
            var ans = MessageBox.Show(
                "Discard this model draft? Nothing has been saved.",
                "Discard Draft",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (ans != MessageBoxResult.OK)
            {
                e.Cancel = true;
                return;
            }
        }
        base.OnClosing(e);
    }
}
