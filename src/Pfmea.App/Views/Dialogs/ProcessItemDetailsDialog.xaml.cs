using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views.Dialogs;

public partial class ProcessItemDetailsDialog : Window
{
    private readonly ProcessItem _item;
    private readonly bool _isNewItem;
    private readonly ObservableCollection<PfmeaRow> _rows;
    private readonly ICollectionView _rowsView;
    private string _baselineJson;
    private readonly Func<bool>? _isXlsxLocked;
    private readonly IReadOnlyList<string?>? _sheetHeaderColors;

    /// <summary>
    /// When set, Apply Changes invokes this with the current row snapshot and KEEPS THE DIALOG OPEN
    /// so the user can continue editing. The handler returns true only when the host persisted the
    /// change; the dirty baseline is reset only on success, so a failed save stays pending instead
    /// of looking saved. When null, Apply falls back to the legacy "set ChangesApplied + close"
    /// behaviour (used by new-item create).
    /// </summary>
    public Func<IReadOnlyList<PfmeaRow>, ApplyOutcome>? ApplyHandler { get; set; }
    private readonly Dictionary<DataGridColumn, string> _columnKeys = new();
    private readonly Dictionary<DataGridColumn, PfmeaColumnDef> _columnDefs = new();
    private string? _activeKey;
    private string? _customerFilter;
    private bool _filterInitializing = true;
    private const string AllCustomersLabel = "ALL";
    private bool _isDirty;

    // Row-reorder selection: the single row currently picked for Move Up/Down (shows the ">" marker).
    // Driven by the grid's cell selection; the marker TextBlocks are tracked so they can be toggled.
    private PfmeaRow? _selectedReorderRow;
    private readonly Dictionary<PfmeaRow, TextBlock> _reorderIndicators = new();

    public bool ChangesApplied { get; private set; }
    public bool DeleteEntireProcessItem { get; private set; }
    public IReadOnlyList<PfmeaRow> EditedRows => _rows;

    public ProcessItemDetailsDialog(
        ProcessItem item, string sourceLabel,
        bool isNewItem = false, Func<bool>? isXlsxLocked = null,
        IReadOnlyList<string?>? sheetHeaderColors = null)
    {
        InitializeComponent();
        _item = item;
        _isNewItem = isNewItem;
        _isXlsxLocked = isXlsxLocked;
        _sheetHeaderColors = sheetHeaderColors;

        HeaderTabLabel.Text = sourceLabel.ToUpperInvariant();
        HeaderCode.Text     = string.IsNullOrWhiteSpace(item.Code) ? "—" : item.Code;
        HeaderName.Text     = string.IsNullOrWhiteSpace(item.Name) ? "(unnamed process item)" : item.Name;

        var cloned = item.Rows.Select(DeepClone).ToList();
        _rows = new ObservableCollection<PfmeaRow>(cloned);
        // A brand-new process item is a pending change from the start, so its baseline is empty.
        _baselineJson = isNewItem ? SerializeRows(Array.Empty<PfmeaRow>()) : SerializeRows(_rows);
        _rows.CollectionChanged += OnRowsChanged;

        _rowsView = CollectionViewSource.GetDefaultView(_rows);
        _rowsView.Filter = RowMatchesCustomer;

        BuildColumns();
        EditGrid.ItemsSource = _rowsView;

        SetupCustomerFilter();
        UpdateMeta();
        RecomputeDirty();
    }

    private void SetupCustomerFilter()
    {
        var customers = _rows
            .Select(r => r.Customer)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct()
            .ToList();
        if (customers.Count >= 2)
        {
            var items = new List<string> { AllCustomersLabel };
            items.AddRange(customers!);
            CustomerFilter.ItemsSource = items;
            CustomerFilter.SelectedIndex = 0;
            _customerFilter = AllCustomersLabel;
            CustomerFilter.Visibility = Visibility.Visible;
        }
        _filterInitializing = false;
    }

    private bool RowMatchesCustomer(object o)
    {
        if (o is not PfmeaRow r) return false;
        if (string.IsNullOrEmpty(_customerFilter) || _customerFilter == AllCustomersLabel) return true;
        return string.Equals(r.Customer, _customerFilter, StringComparison.Ordinal);
    }

    private void OnCustomerFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filterInitializing) return;
        _customerFilter = CustomerFilter.SelectedItem as string;
        _rowsView.Refresh();
        UpdateReorderButtons();
    }

    private void BuildColumns()
    {
        EditGrid.Columns.Clear();
        _columnKeys.Clear();
        _columnDefs.Clear();

        // Let rows grow to fit wrapped text instead of clipping at the fixed style height.
        EditGrid.RowHeight = double.NaN;
        EditGrid.MinRowHeight = 36;

        // Far-left row-selection indicator column (shows a bold ">" on the selected row, no checkbox).
        // Not registered in _columnKeys/_columnDefs so the colour-group toggle and editor ignore it.
        EditGrid.Columns.Add(BuildReorderIndicatorColumn());

        var baseHeaderStyle = (Style)Application.Current.FindResource("GridHeader.Editor");
        var displayStyle = MakeWrapDisplayStyle();

        for (int i = 0; i < PfmeaColumnSchema.Columns.Length; i++)
        {
            var def = PfmeaColumnSchema.Columns[i];
            var colorToken = PfmeaColumnSchema.ColorFor(i, _sheetHeaderColors);

            var col = new DataGridTextColumn
            {
                Header = def.Header,
                Binding = new Binding(def.Property)
                {
                    Mode = BindingMode.OneWay,
                    TargetNullValue = string.Empty,
                },
                Width = 180,
                HeaderStyle = MakeHeaderStyle(baseHeaderStyle, colorToken),
                ElementStyle = displayStyle,
            };
            EditGrid.Columns.Add(col);
            _columnKeys[col] = PfmeaColumnSchema.ColorKey(colorToken);
            _columnDefs[col] = def;
        }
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
        s.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        s.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, "Click to show only this colour group; click again to show all columns."));
        s.Setters.Add(new EventSetter(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnHeaderClicked)));
        return s;
    }

    private void OnHeaderClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridColumnHeader header || header.Column == null) return;
        if (!_columnKeys.TryGetValue(header.Column, out var key)) return;

        _activeKey = _activeKey == null ? key : null;
        ApplyColumnVisibility();
    }

    private void ApplyColumnVisibility()
    {
        foreach (var col in EditGrid.Columns)
        {
            if (!_columnKeys.TryGetValue(col, out var key)) continue;
            col.Visibility = (_activeKey == null || key == _activeKey)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void UpdateMeta()
    {
        var n = _rows.Count;
        var bits = new List<string> { $"{n} row{(n == 1 ? "" : "s")}" };
        if (_isDirty) bits.Add("unsaved changes");
        HeaderMeta.Text = string.Join("  ·  ", bits);
    }

    private void RecomputeDirty()
    {
        var current = SerializeRows(_rows);
        var dirty = current != _baselineJson;
        if (dirty != _isDirty)
        {
            _isDirty = dirty;
            ApplyBtn.IsEnabled = _isDirty;
            DirtyHint.Text = _isDirty ? "You have unsaved changes." : string.Empty;
            UpdateMeta();
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Reset)
            RecomputeDirty();
    }

    private void OnSelectedCellsChanged(object? sender, SelectedCellsChangedEventArgs e)
    {
        var row = EditGrid.SelectedCells.Count > 0 ? EditGrid.SelectedCells[0].Item as PfmeaRow : null;
        DeleteBtn.IsEnabled = row != null;
        // Selecting a cell also picks its row as the reorder target (shows the ">" marker).
        SetReorderSelection(row);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        PfmeaRow? target = null;
        if (EditGrid.SelectedCells.Count > 0 && EditGrid.SelectedCells[0].Item is PfmeaRow row)
            target = row;
        else if (EditGrid.CurrentCell.Item is PfmeaRow current)
            target = current;

        if (target == null) return;

        var idx = _rows.IndexOf(target);
        if (idx < 0) return;

        if (_rows.Count == 1)
        {
            var resp = MessageBox.Show(
                "This is the last remaining item row for the selected process item and code.\n\n" +
                "Deleting this row will also remove the entire process item and code entry " +
                "from JSON and the Excel file.\n\n" +
                "Are you sure you want to proceed?",
                "Confirm Delete Process Item",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (resp != MessageBoxResult.OK) return;

            // Check the lock before committing so nothing is lost if Excel is open.
            if (WarnIfXlsxLocked()) return;

            // Warning IS the commit for whole-item deletion — no separate Apply Changes step.
            DeleteEntireProcessItem = true;
            ChangesApplied = true;
            DialogResult = true;
            Close();
            return;
        }

        var confirm = MessageBox.Show(
            "Delete this row?\n\n" +
            "This is a pending change and will only be saved to JSON and the Excel file " +
            "when you click Apply Changes.",
            "Confirm Delete Row",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return;

        if (ReferenceEquals(target, _selectedReorderRow))
            SetReorderSelection(null);

        _rows.RemoveAt(idx);

        if (_rows.Count > 0 && EditGrid.Columns.Count > 0)
        {
            var nextIdx = Math.Min(idx, _rows.Count - 1);
            var next = _rows[nextIdx];
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    EditGrid.CurrentCell = new DataGridCellInfo(next, EditGrid.Columns[0]);
                    EditGrid.ScrollIntoView(next);
                }
                catch
                {
                }
            }), DispatcherPriority.Background);
        }
        else
        {
            DeleteBtn.IsEnabled = false;
        }
    }

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0 || EditGrid.Columns.Count == 0) return;

        DataGridCellInfo target;
        if (EditGrid.SelectedCells.Count > 0 &&
            EditGrid.SelectedCells[0].Column != null &&
            EditGrid.SelectedCells[0].Item != null)
        {
            target = EditGrid.SelectedCells[0];
        }
        else if (EditGrid.CurrentCell.Column != null && EditGrid.CurrentCell.Item != null)
        {
            target = EditGrid.CurrentCell;
        }
        else
        {
            // Columns[0] is the reorder checkbox; fall back to the first real data column.
            var fallbackCol = EditGrid.Columns.Count > 1 ? EditGrid.Columns[1] : EditGrid.Columns[0];
            target = new DataGridCellInfo(_rows[0], fallbackCol);
        }

        OpenCellEditor(target.Column, target.Item);
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var cell = FindParentCell(e.OriginalSource as DependencyObject);
        if (cell == null) return;
        OpenCellEditor(cell.Column, cell.DataContext);
        e.Handled = true;
    }

    private void OpenCellEditor(DataGridColumn? column, object? item)
    {
        if (column == null || item is not PfmeaRow row) return;
        if (!_columnDefs.TryGetValue(column, out var def)) return;
        if (def.Kind == PfmeaColumnKind.ReadOnly) return; // Customer column is read-only

        var dlg = new EditCellDialog(def.Header, def.Get(row), def.Kind) { Owner = this };
        if (dlg.ShowDialog() != true) return;

        var newValue = string.IsNullOrEmpty(dlg.ResultText) ? null : dlg.ResultText;
        PfmeaColumnSchema.SetValue(row, def.Property, newValue);

        EditGrid.Items.Refresh();
        RecomputeDirty();
    }

    private static DataGridCell? FindParentCell(DependencyObject? src)
    {
        while (src != null && src is not DataGridCell)
            src = VisualTreeHelper.GetParent(src);
        return src as DataGridCell;
    }

    private void OnAddRowClick(object sender, RoutedEventArgs e)
    {
        var dlg = new AddPfmeaRowDialog(_item, HeaderTabLabel.Text)
        {
            Owner = this,
        };

        var ok = dlg.ShowDialog();
        if (ok != true || dlg.ResultRow == null) return;

        _rows.Add(dlg.ResultRow);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                EditGrid.SelectedItem = dlg.ResultRow;
                EditGrid.ScrollIntoView(dlg.ResultRow);
            }
            catch
            {
                // The row is in _rows; if scroll fails the user can still find it.
            }
        }), DispatcherPriority.Background);
    }

    private bool WarnIfXlsxLocked()
    {
        if (_isXlsxLocked != null && _isXlsxLocked())
        {
            MessageBox.Show(
                "The masterlist Excel file is currently open.\n" +
                "Please close the file before applying changes, then try again.",
                "Excel File Locked",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return true;
        }
        return false;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        EditGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        EditGrid.CommitEdit(DataGridEditingUnit.Row, true);

        // Check the lock before persisting so the user's input is preserved if Excel is open.
        if (WarnIfXlsxLocked()) return;

        var result = MessageBox.Show(
            $"Apply {_rows.Count} row{(_rows.Count == 1 ? "" : "s")} to JSON and update the Excel file?",
            "Confirm Apply Changes",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.OK) return;

        if (ApplyHandler != null)
        {
            // Stay-open mode: persist via the host handler and KEEP the dialog open so the user can
            // keep editing. Re-baseline (clearing dirty) only on success; warn on failure; and stay
            // quietly pending when the user deliberately cancelled (e.g. declined the model-impact prompt).
            switch (ApplyHandler(_rows))
            {
                case ApplyOutcome.Applied:
                    _baselineJson = SerializeRows(_rows);
                    RecomputeDirty();
                    break;
                case ApplyOutcome.Failed:
                    MessageBox.Show(
                        "Your changes could not be saved and remain pending.\n" +
                        "See the status bar for details, then try Apply Changes again.",
                        "Save Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    break;
                case ApplyOutcome.Cancelled:
                    // Changes remain pending; the user chose not to proceed.
                    break;
            }
            return;
        }

        // Legacy close-on-apply (still used by the new-item creation flow so its caller can
        // observe ChangesApplied/EditedRows after ShowDialog returns).
        ChangesApplied = true;
        DialogResult = true;
        Close();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!ChangesApplied && _isDirty)
        {
            var ans = MessageBox.Show(
                "You have unsaved changes. Discard and close?",
                "Discard Changes",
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

    private static PfmeaRow DeepClone(PfmeaRow source)
    {
        var json = JsonSerializer.Serialize(source);
        return JsonSerializer.Deserialize<PfmeaRow>(json) ?? new PfmeaRow();
    }

    private static string SerializeRows(IEnumerable<PfmeaRow> rows)
        => JsonSerializer.Serialize(rows.ToList());

    // ---- Row reorder ------------------------------------------------------

    // The far-left indicator column: a bold ">" rendered only on the currently selected row.
    private DataGridTemplateColumn BuildReorderIndicatorColumn()
    {
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetValue(TextBlock.TextProperty, ">");
        factory.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        factory.SetValue(TextBlock.FontSizeProperty, 16.0);
        factory.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        factory.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        factory.SetValue(TextBlock.ForegroundProperty, (Brush)Application.Current.FindResource("AccentInk"));
        factory.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler(OnIndicatorLoaded));

        return new DataGridTemplateColumn
        {
            Header = string.Empty,
            Width = new DataGridLength(36),
            CanUserResize = false,
            CanUserSort = false,
            CellTemplate = new DataTemplate { VisualTree = factory },
        };
    }

    private void OnIndicatorLoaded(object sender, RoutedEventArgs e)
    {
        // Containers can detach/reattach across Items.Refresh and reordering; keep a live map so the
        // marker can be toggled, and restore this cell's visibility from the canonical selection.
        if (sender is not TextBlock tb || tb.DataContext is not PfmeaRow row) return;
        _reorderIndicators[row] = tb;
        tb.Visibility = ReferenceEquals(row, _selectedReorderRow) ? Visibility.Visible : Visibility.Hidden;
    }

    private void SetReorderSelection(PfmeaRow? row)
    {
        if (!ReferenceEquals(row, _selectedReorderRow))
        {
            if (_selectedReorderRow != null && _reorderIndicators.TryGetValue(_selectedReorderRow, out var oldTb))
                oldTb.Visibility = Visibility.Hidden;
            _selectedReorderRow = row;
            if (row != null && _reorderIndicators.TryGetValue(row, out var newTb))
                newTb.Visibility = Visibility.Visible;
        }
        UpdateReorderButtons();
    }

    private void RefreshReorderIndicators()
    {
        foreach (var kv in _reorderIndicators)
            kv.Value.Visibility = ReferenceEquals(kv.Key, _selectedReorderRow) ? Visibility.Visible : Visibility.Hidden;
    }

    private void UpdateReorderButtons()
    {
        // Reordering is only valid over the full, unfiltered list (Move works on _rows indices),
        // so disable it while a specific customer filter is active.
        var filtered = !string.IsNullOrEmpty(_customerFilter) && _customerFilter != AllCustomersLabel;
        var hasSelection = _selectedReorderRow != null;
        MoveUpBtn.IsEnabled   = !filtered && hasSelection && FindNeighbourIndex(_selectedReorderRow!, -1) != null;
        MoveDownBtn.IsEnabled = !filtered && hasSelection && FindNeighbourIndex(_selectedReorderRow!, +1) != null;
    }

    private int? FindNeighbourIndex(PfmeaRow row, int direction)
    {
        var idx = _rows.IndexOf(row);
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

        // ObservableCollection.Move fires CollectionChanged(Action=Move). OnRowsChanged then calls
        // RecomputeDirty(), which sees the JSON baseline differ and enables Apply Changes. The cell
        // selection is item-based so the moved row stays selected.
        _rows.Move(oldIdx, neighbour.Value);

        RefreshReorderIndicators();
        try { EditGrid.ScrollIntoView(_selectedReorderRow); } catch { }
        UpdateReorderButtons();
    }
}
