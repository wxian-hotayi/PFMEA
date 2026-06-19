using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views.Dialogs;

public partial class ProcessItemViewDialog : Window
{
    private const double ColumnWidth = 180;
    private const double RowMinHeight = 36;

    private readonly IReadOnlyList<string?>? _sheetHeaderColors;
    private readonly IReadOnlyList<PfmeaRow> _allRows;
    private string? _activeKey;
    private string? _customerFilter;
    private bool _initializing = true;
    private const string AllCustomersLabel = "ALL";

    public ProcessItemViewDialog(ProcessItem item, string sourceLabel, IReadOnlyList<string?>? sheetHeaderColors = null)
    {
        InitializeComponent();
        _sheetHeaderColors = sheetHeaderColors;
        _allRows = item.Rows;

        HeaderTabLabel.Text = sourceLabel.ToUpperInvariant();
        HeaderCode.Text     = string.IsNullOrWhiteSpace(item.Code) ? "—" : item.Code;
        HeaderName.Text     = string.IsNullOrWhiteSpace(item.Name) ? "(unnamed process item)" : item.Name;

        var rowCount = item.Rows.Count;
        var extraBits = new List<string> { $"{rowCount} row{(rowCount == 1 ? "" : "s")}" };
        extraBits.Add("click a header to show only its colour group");
        HeaderMeta.Text = string.Join("  ·  ", extraBits);

        SetupCustomerFilter();
        BuildDetailGrid(GetVisibleRows());
    }

    private void SetupCustomerFilter()
    {
        var customers = _allRows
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
        _initializing = false;
    }

    private IReadOnlyList<PfmeaRow> GetVisibleRows()
    {
        if (string.IsNullOrEmpty(_customerFilter) || _customerFilter == AllCustomersLabel)
            return _allRows;
        return _allRows
            .Where(r => string.Equals(r.Customer, _customerFilter, StringComparison.Ordinal))
            .ToList();
    }

    private void OnCustomerFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _customerFilter = CustomerFilter.SelectedItem as string;
        BuildDetailGrid(GetVisibleRows());
        if (_activeKey != null) ApplyColumnVisibility();
    }

    private void BuildDetailGrid(IReadOnlyList<PfmeaRow> rows)
    {
        var columns = PfmeaColumnSchema.Columns;

        DetailGrid.Children.Clear();
        DetailGrid.RowDefinitions.Clear();
        DetailGrid.ColumnDefinitions.Clear();

        for (int c = 0; c < columns.Length; c++)
            DetailGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnWidth) });

        DetailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < columns.Length; c++)
            DetailGrid.Children.Add(BuildHeaderCell(columns[c], c, PfmeaColumnSchema.ColorFor(c, _sheetHeaderColors)));

        if (rows.Count == 0)
        {
            var empty = BuildDataCell("(no PFMEA rows for this process item)", row: 0, col: 0, colSpan: columns.Length, rowSpan: 1, italic: true);
            DetailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = RowMinHeight });
            Grid.SetRow(empty, 1);
            DetailGrid.Children.Add(empty);
            return;
        }

        for (int i = 0; i < rows.Count; i++)
            DetailGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = RowMinHeight });

        for (int c = 0; c < columns.Length; c++)
        {
            var get = columns[c].Get;
            int i = 0;
            while (i < rows.Count)
            {
                var current = Normalize(get(rows[i]));
                int j = i + 1;
                while (j < rows.Count && Normalize(get(rows[j])) == current)
                    j++;

                var span = j - i;
                var cell = BuildDataCell(get(rows[i]), row: i + 1, col: c, colSpan: 1, rowSpan: span, italic: false);
                DetailGrid.Children.Add(cell);
                i = j;
            }
        }
    }

    private static string Normalize(string? s) => string.IsNullOrWhiteSpace(s) ? string.Empty : s.Trim();

    private Border BuildHeaderCell(PfmeaColumnDef def, int col, string? colorToken)
    {
        var tb = new TextBlock
        {
            Text = def.Header,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(PfmeaColumnSchema.HeaderText),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var border = new Border
        {
            Background = PfmeaColumnSchema.HeaderBrush(colorToken),
            BorderBrush = new SolidColorBrush(PfmeaColumnSchema.HeaderBorder),
            BorderThickness = new Thickness(0, 0, 1, 1),
            Padding = new Thickness(10, 8, 10, 8),
            Cursor = Cursors.Hand,
            Tag = col,
            ToolTip = "Click to show only this colour group; click again to show all columns.",
            Child = tb,
        };
        border.MouseLeftButtonUp += OnHeaderClicked;

        Grid.SetRow(border, 0);
        Grid.SetColumn(border, col);
        return border;
    }

    private static Border BuildDataCell(string? text, int row, int col, int colSpan, int rowSpan, bool italic)
    {
        var display = string.IsNullOrWhiteSpace(text) ? string.Empty : text!.Trim();

        var tb = new TextBlock
        {
            Text = display,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            Foreground = (Brush)Application.Current.FindResource(display.Length == 0 ? "Ink4" : "Ink"),
        };

        if (italic) tb.FontStyle = FontStyles.Italic;

        var border = new Border
        {
            Background = (Brush)Application.Current.FindResource("Panel"),
            BorderBrush = (Brush)Application.Current.FindResource("Line"),
            BorderThickness = new Thickness(0, 0, 1, 1),
            Padding = new Thickness(10, 8, 10, 8),
            Child = tb,
        };

        Grid.SetRow(border, row);
        Grid.SetColumn(border, col);
        if (colSpan > 1) Grid.SetColumnSpan(border, colSpan);
        if (rowSpan > 1) Grid.SetRowSpan(border, rowSpan);
        return border;
    }

    private void OnHeaderClicked(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not int col) return;
        var key = PfmeaColumnSchema.ColorKey(PfmeaColumnSchema.ColorFor(col, _sheetHeaderColors));
        _activeKey = _activeKey == null ? key : null;
        ApplyColumnVisibility();
    }

    private bool IsColumnVisible(int schemaIndex) =>
        _activeKey == null ||
        PfmeaColumnSchema.ColorKey(PfmeaColumnSchema.ColorFor(schemaIndex, _sheetHeaderColors)) == _activeKey;

    private void ApplyColumnVisibility()
    {
        var columns = PfmeaColumnSchema.Columns;

        for (int c = 0; c < columns.Length; c++)
            DetailGrid.ColumnDefinitions[c].Width = IsColumnVisible(c) ? new GridLength(ColumnWidth) : new GridLength(0);

        foreach (UIElement child in DetailGrid.Children)
        {
            if (Grid.GetColumnSpan(child) > 1) continue; // full-width banners (empty-state) stay
            var c = Grid.GetColumn(child);
            if (c < 0 || c >= columns.Length) continue;
            child.Visibility = IsColumnVisible(c) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
