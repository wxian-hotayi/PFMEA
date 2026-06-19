using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pfmea.App.Views.Dialogs; // PfmeaColumnSchema / PfmeaColumnDef (same assembly, internal)
using Pfmea.Domain.Models;

namespace Pfmea.App.Views.Sections;

/// <summary>
/// Renders one PFMEA sheet of a model as a single read-only, Excel-like grid: every process item and
/// every row, in order. Every column comes from the one unified <see cref="PfmeaColumnSchema"/> (the
/// full Excel header — Customer, Remark, Process Item Code, Process Item, then the PFMEA data
/// columns); nothing is hidden. The columns carry the Excel header colours; clicking a coloured
/// header shows only that colour group (click again to restore). Values that repeat down a column are
/// merged within each process item block, matching the Excel layout.
/// </summary>
public partial class ModelSheetView : UserControl
{
    private const double ColumnWidth = 180;
    private const double RowMinHeight = 36;

    private IReadOnlyList<string?>? _sheetHeaderColors;
    private string? _activeKey; // active colour-group filter; null = show all

    public ModelSheetView()
    {
        InitializeComponent();
    }

    /// <summary>Builds the grid for the given sheet. Call once after construction.</summary>
    public void Load(IReadOnlyList<ProcessItem> items, IReadOnlyList<string?>? sheetHeaderColors)
    {
        _sheetHeaderColors = sheetHeaderColors;
        _activeKey = null;
        BuildGrid(items ?? Array.Empty<ProcessItem>());
    }

    private void BuildGrid(IReadOnlyList<ProcessItem> items)
    {
        var columns = PfmeaColumnSchema.Columns;

        SheetGrid.Children.Clear();
        SheetGrid.RowDefinitions.Clear();
        SheetGrid.ColumnDefinitions.Clear();

        // Every column comes from the unified schema (Customer, Remark, Code, Process Item, then the
        // PFMEA data columns) — rendered once, in schema order, with nothing hidden.
        for (int c = 0; c < columns.Length; c++)
            SheetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnWidth) });

        // Header row.
        SheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < columns.Length; c++)
            SheetGrid.Children.Add(BuildHeaderCell(columns[c], c, PfmeaColumnSchema.ColorFor(c, _sheetHeaderColors)));

        var totalRows = items.Sum(i => i.Rows.Count);
        if (totalRows == 0)
        {
            SheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = RowMinHeight });
            var empty = BuildDataCell("(this sheet has no process items)", row: 1, col: 0,
                colSpan: columns.Length, rowSpan: 1, italic: true);
            SheetGrid.Children.Add(empty);
            return;
        }

        for (int i = 0; i < totalRows; i++)
            SheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = RowMinHeight });

        int gridRow = 1; // first data row (header is row 0)
        foreach (var item in items)
        {
            var rows = item.Rows;
            if (rows.Count == 0) continue;

            // Data columns: merge consecutive equal values WITHIN this item block (reset per item).
            for (int c = 0; c < columns.Length; c++)
            {
                var get = columns[c].Get;
                int i2 = 0;
                while (i2 < rows.Count)
                {
                    var current = Normalize(get(rows[i2]));
                    int j = i2 + 1;
                    while (j < rows.Count && Normalize(get(rows[j])) == current) j++;
                    var span = j - i2;
                    SheetGrid.Children.Add(BuildDataCell(
                        get(rows[i2]), gridRow + i2, c, colSpan: 1, rowSpan: span, italic: false));
                    i2 = j;
                }
            }

            gridRow += rows.Count;
        }

        ApplyColumnVisibility();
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
        if (col < 0 || col >= PfmeaColumnSchema.Columns.Length) return;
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
            SheetGrid.ColumnDefinitions[c].Width =
                IsColumnVisible(c) ? new GridLength(ColumnWidth) : new GridLength(0);

        foreach (UIElement child in SheetGrid.Children)
        {
            if (Grid.GetColumnSpan(child) > 1) continue;  // full-width banner (empty state) stays
            var col = Grid.GetColumn(child);
            if (col < 0 || col >= columns.Length) continue;
            child.Visibility = IsColumnVisible(col) ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
