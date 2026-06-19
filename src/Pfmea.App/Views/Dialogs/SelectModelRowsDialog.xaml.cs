using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using Pfmea.App.ViewModels;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views.Dialogs;

public partial class SelectModelRowsDialog : Window
{
    private readonly ObservableCollection<ModelRowSelectionViewModel> _rows;
    private readonly System.ComponentModel.ICollectionView _rowsView;
    private readonly IReadOnlyList<string?>? _sheetHeaderColors;
    private readonly Dictionary<DataGridColumn, string> _columnKeys = new();
    private string? _activeKey;
    private ModelRowSelectionViewModel? _selectedReorderRow; // the row picked for Move Up/Down (">" marker)

    /// <summary>The rows chosen for the model (all General + ticked Special), deep-copied, in order.</summary>
    public List<PfmeaRow>? ResultRows { get; private set; }

    public SelectModelRowsDialog(
        ProcessItem masterlistItem,
        ISet<int>? preselectedSpecialRowIndices,
        string sourceLabel,
        IReadOnlyList<string?>? sheetHeaderColors = null)
    {
        InitializeComponent();
        _sheetHeaderColors = sheetHeaderColors;

        HeaderTabLabel.Text = sourceLabel.ToUpperInvariant();
        HeaderCode.Text = string.IsNullOrWhiteSpace(masterlistItem.Code) ? "—" : masterlistItem.Code;
        HeaderName.Text = string.IsNullOrWhiteSpace(masterlistItem.Name) ? "(unnamed process item)" : masterlistItem.Name;

        _rows = new ObservableCollection<ModelRowSelectionViewModel>(
            masterlistItem.Rows.Select(r =>
            {
                // All rows are now mandatory (General/Special classification abolished).
                const bool locked = true;
                return new ModelRowSelectionViewModel(r, locked, isIncluded: true);
            }));

        _rowsView = System.Windows.Data.CollectionViewSource.GetDefaultView(_rows);

        BuildColumns();
        RowsGrid.ItemsSource = _rowsView;
        UpdateCountHint();
    }

    private void BuildColumns()
    {
        RowsGrid.Columns.Clear();
        _columnKeys.Clear();
        RowsGrid.RowHeight = double.NaN;
        RowsGrid.MinRowHeight = 36;

        // Leftmost: row-selection indicator (">") for reordering; then the inclusion checkbox.
        RowsGrid.Columns.Add(BuildReorderIndicatorColumn());
        RowsGrid.Columns.Add(BuildCheckBoxColumn());

        var baseHeaderStyle = (Style)Application.Current.FindResource("GridHeader.Editor");
        var displayStyle = MakeWrapDisplayStyle();

        for (int i = 0; i < PfmeaColumnSchema.Columns.Length; i++)
        {
            var def = PfmeaColumnSchema.Columns[i];
            var colorToken = PfmeaColumnSchema.ColorFor(i, _sheetHeaderColors);

            var col = new DataGridTextColumn
            {
                Header = def.Header,
                Binding = new Binding("Row." + def.Property)
                {
                    Mode = BindingMode.OneWay,
                    TargetNullValue = string.Empty,
                },
                Width = 180,
                HeaderStyle = MakeHeaderStyle(baseHeaderStyle, colorToken),
                ElementStyle = displayStyle,
            };
            RowsGrid.Columns.Add(col);
            _columnKeys[col] = PfmeaColumnSchema.ColorKey(colorToken);
        }
    }

    private void OnHeaderClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not DataGridColumnHeader header || header.Column == null) return;
        if (!_columnKeys.TryGetValue(header.Column, out var key)) return;

        _activeKey = _activeKey == null ? key : null;
        ApplyColumnVisibility();
    }

    private void ApplyColumnVisibility()
    {
        foreach (var col in RowsGrid.Columns)
        {
            if (!_columnKeys.TryGetValue(col, out var key)) continue; // checkbox column stays visible
            col.Visibility = (_activeKey == null || key == _activeKey)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private DataGridTemplateColumn BuildCheckBoxColumn()
    {
        var factory = new FrameworkElementFactory(typeof(CheckBox));
        factory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        factory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        factory.SetBinding(ToggleButton.IsCheckedProperty,
            new Binding(nameof(ModelRowSelectionViewModel.IsIncluded))
            {
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            });
        factory.SetBinding(UIElement.IsEnabledProperty,
            new Binding(nameof(ModelRowSelectionViewModel.IsSelectable)));
        factory.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => UpdateCountHint()));
        factory.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => UpdateCountHint()));

        return new DataGridTemplateColumn
        {
            Header = string.Empty,
            Width = new DataGridLength(40),
            CanUserResize = false,
            CanUserSort = false,
            CellTemplate = new DataTemplate { VisualTree = factory },
        };
    }

    private static Style MakeWrapDisplayStyle()
    {
        var s = new Style(typeof(TextBlock));
        s.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        s.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Top));
        s.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(0, 6, 0, 6)));
        return s;
    }

    private Style MakeHeaderStyle(Style baseStyle, string? colorToken)
    {
        var s = new Style(typeof(DataGridColumnHeader), baseStyle);
        s.Setters.Add(new Setter(Control.BackgroundProperty, PfmeaColumnSchema.HeaderBrush(colorToken)));
        s.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(PfmeaColumnSchema.HeaderText)));
        s.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(PfmeaColumnSchema.HeaderBorder)));
        s.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        s.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        s.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        s.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));
        s.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, "Click to show only this colour group; click again to show all columns."));
        s.Setters.Add(new EventSetter(UIElement.PreviewMouseLeftButtonUpEvent,
            new System.Windows.Input.MouseButtonEventHandler(OnHeaderClicked)));
        return s;
    }

    private void UpdateCountHint()
    {
        if (CountHint == null) return;
        var total = _rows.Count;
        CountHint.Text = $"{total} row{(total == 1 ? "" : "s")} selected (all mandatory)";
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "You are about to add the selected process item and selected rows into this model. " +
            "Do you wish to continue?",
            "Confirm Selection",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        ResultRows = _rows
            .Where(r => r.IsIncluded)
            .Select(r => DeepClone(r.Row))
            .ToList();

        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private static PfmeaRow DeepClone(PfmeaRow source)
    {
        var json = JsonSerializer.Serialize(source);
        return JsonSerializer.Deserialize<PfmeaRow>(json) ?? new PfmeaRow();
    }

    // ---- Row-selection indicator + reorder --------------------------------

    /// <summary>Leftmost column: a bold ">" shown only on the reorder-selected row (driven by the
    /// row view-model's IsReorderSelected via a trigger, so it updates automatically).</summary>
    private DataGridTemplateColumn BuildReorderIndicatorColumn()
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextProperty, ">"));
        style.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        style.Setters.Add(new Setter(TextBlock.FontSizeProperty, 16.0));
        style.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center));
        style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)Application.Current.FindResource("AccentInk")));
        style.Setters.Add(new Setter(TextBlock.VisibilityProperty, Visibility.Hidden));
        var trigger = new System.Windows.DataTrigger
        {
            Binding = new Binding(nameof(ModelRowSelectionViewModel.IsReorderSelected)),
            Value = true,
        };
        trigger.Setters.Add(new Setter(TextBlock.VisibilityProperty, Visibility.Visible));
        style.Triggers.Add(trigger);

        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetValue(FrameworkElement.StyleProperty, style);

        return new DataGridTemplateColumn
        {
            Header = string.Empty,
            Width = new DataGridLength(36),
            CanUserResize = false,
            CanUserSort = false,
            CellTemplate = new DataTemplate { VisualTree = factory },
        };
    }

    private void OnSelectedCellsChanged(object sender, SelectedCellsChangedEventArgs e)
    {
        var vm = RowsGrid.SelectedCells.Count > 0
            ? RowsGrid.SelectedCells[0].Item as ModelRowSelectionViewModel
            : null;
        SetReorderSelection(vm);
    }

    private void SetReorderSelection(ModelRowSelectionViewModel? vm)
    {
        if (!ReferenceEquals(vm, _selectedReorderRow))
        {
            if (_selectedReorderRow != null) _selectedReorderRow.IsReorderSelected = false;
            _selectedReorderRow = vm;
            if (vm != null) vm.IsReorderSelected = true;
        }
        UpdateReorderButtons();
    }

    private void UpdateReorderButtons()
    {
        var has = _selectedReorderRow != null;
        MoveUpBtn.IsEnabled   = has && FindNeighbourIndex(_selectedReorderRow!, -1) != null;
        MoveDownBtn.IsEnabled = has && FindNeighbourIndex(_selectedReorderRow!, +1) != null;
    }

    private int? FindNeighbourIndex(ModelRowSelectionViewModel vm, int direction)
    {
        var idx = _rows.IndexOf(vm);
        if (idx < 0) return null;
        var neighbour = idx + direction;
        return neighbour >= 0 && neighbour < _rows.Count ? neighbour : (int?)null;
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e)   => MoveSelected(-1);
    private void OnMoveDownClick(object sender, RoutedEventArgs e) => MoveSelected(+1);

    private void MoveSelected(int direction)
    {
        if (_selectedReorderRow == null) return;
        var neighbour = FindNeighbourIndex(_selectedReorderRow, direction);
        if (neighbour == null) return;

        var oldIdx = _rows.IndexOf(_selectedReorderRow);
        if (oldIdx < 0) return;

        // Reorder the source list; Confirm gathers included rows in this order, so the model keeps
        // the new sequence. The row stays selected (cell info is item-based).
        _rows.Move(oldIdx, neighbour.Value);

        try { RowsGrid.ScrollIntoView(_selectedReorderRow); } catch { }
        UpdateReorderButtons();
    }
}
