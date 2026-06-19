using System.Windows;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

/// <summary>Read-only side-by-side comparison of two revision snapshots: one shared set of tabs
/// (Cover / SMT / BE / Shipping), each showing the same sheet for both revisions. Like
/// <see cref="ModelViewWindow"/>, the per-sheet grids are populated in code-behind.</summary>
public partial class CompareRevisionsWindow : Window
{
    public CompareRevisionsWindow(CompareRevisionsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;

        SmtLeft.Load(vm.Left.SmtItems, vm.Left.SmtColors);
        SmtRight.Load(vm.Right.SmtItems, vm.Right.SmtColors);
        BeLeft.Load(vm.Left.BeItems, vm.Left.BeColors);
        BeRight.Load(vm.Right.BeItems, vm.Right.BeColors);
        ShippingLeft.Load(vm.Left.ShippingItems, vm.Left.ShippingColors);
        ShippingRight.Load(vm.Right.ShippingItems, vm.Right.ShippingColors);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
