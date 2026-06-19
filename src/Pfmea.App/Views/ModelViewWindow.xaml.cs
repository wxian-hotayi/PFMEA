using System.ComponentModel;
using System.Windows;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

/// <summary>
/// Read-only window showing the entire model: a Cover tab plus one full Excel-like grid per PFMEA
/// sheet (all process items and rows). No editing — review only.
///
/// For the shared "Masterlist View" usage the view-model exposes an in-memory customer filter; when the
/// selected customer changes the displayed Smt/Be/ShippingItems change, and the three grids are rebuilt
/// here. For ordinary model views the filter is absent, those properties never change, and the grids are
/// built exactly once — behaviourally identical to before.
/// </summary>
public partial class ModelViewWindow : Window
{
    private readonly ModelViewViewModel _vm;

    public ModelViewWindow(ModelViewViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        _vm = vm;

        LoadAllGrids();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        Unloaded += (_, _) => _vm.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The customer filter changing rebuilds all three grids once with the new filtered lists.
        // For ordinary model views the filter is absent and SelectedCustomer never changes.
        if (e.PropertyName == nameof(ModelViewViewModel.SelectedCustomer))
            LoadAllGrids();
    }

    private void LoadAllGrids()
    {
        SmtSheetView.Load(_vm.SmtItems, _vm.SmtColors);
        BeSheetView.Load(_vm.BeItems, _vm.BeColors);
        ShippingSheetView.Load(_vm.ShippingItems, _vm.ShippingColors);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
