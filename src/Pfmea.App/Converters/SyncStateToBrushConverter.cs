using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Pfmea.Services.Sync;

namespace Pfmea.App.Converters;

/// <summary>
/// Resolves a brush for a <see cref="SyncState"/>. The optional ConverterParameter selects which
/// facet of the status pill to colour: "dot" (default, the indicator fill), "bg" (pill background)
/// or "ink" (pill text). Reuses the status palette in Colors.xaml.
/// </summary>
public sealed class SyncStateToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not SyncState state) return Brushes.Transparent;

        var facet = (parameter as string)?.ToLowerInvariant() ?? "dot";
        var key = facet switch
        {
            "bg" => state switch
            {
                SyncState.InSync  => "OkBg",
                SyncState.Empty   => "WarnBg",
                SyncState.Drifted => "DriftBg",
                SyncState.Invalid => "DangerBg",
                SyncState.Importable => "WarnBg",
                SyncState.NotImportable => "DangerBg",
                SyncState.MissingData => "DangerBg",
                SyncState.NoXlsx  => "Canvas",
                _ => "Canvas"
            },
            "ink" => state switch
            {
                SyncState.InSync  => "OkInk",
                SyncState.Empty   => "WarnInk",
                SyncState.Drifted => "DriftInk",
                SyncState.Invalid => "Danger",
                SyncState.Importable => "WarnInk",
                SyncState.NotImportable => "Danger",
                SyncState.MissingData => "Danger",
                SyncState.NoXlsx  => "Ink3",
                _ => "Ink3"
            },
            _ => state switch // "dot"
            {
                SyncState.InSync  => "Dot.InSync",
                SyncState.Empty   => "Dot.Empty",
                SyncState.Drifted => "Dot.Drifted",
                SyncState.Invalid => "Danger",
                SyncState.Importable => "Dot.Empty",
                SyncState.NotImportable => "Danger",
                SyncState.MissingData => "Danger",
                SyncState.NoXlsx  => "Dot.NoXlsx",
                _ => "Dot.NoXlsx"
            }
        };

        return Application.Current.Resources[key] as Brush ?? Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class SyncStateToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not SyncState state) return string.Empty;
        return state switch
        {
            SyncState.InSync  => "In sync",
            SyncState.Empty   => "Empty",
            SyncState.Drifted => "Drifted",
            SyncState.Invalid => "Invalid",
            SyncState.Importable => "Importable",
            SyncState.NotImportable => "Not importable",
            SyncState.MissingData => "Missing data",
            SyncState.NoXlsx  => string.Empty, // no indicator shown for an unlinked Excel
            _ => string.Empty
        };
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Builds the sync-pill label from [SyncState, int mismatchCount]. Drifted shows the change count;
/// the others show a fixed phrase.
/// </summary>
public sealed class SyncStatePillTextConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var state = values.Length > 0 && values[0] is SyncState s ? s : SyncState.NoXlsx;
        var count = values.Length > 1 && values[1] is int c ? c : 0;

        return state switch
        {
            SyncState.InSync  => "In sync",
            SyncState.Empty   => "Empty",
            SyncState.Drifted => $"{count} change{(count == 1 ? "" : "s")}",
            SyncState.Invalid => count > 0 ? $"Invalid ({count})" : "Invalid",
            SyncState.Importable => "Importable",
            SyncState.NotImportable => "Not importable",
            SyncState.MissingData => "Missing data",
            SyncState.NoXlsx  => string.Empty, // no indicator shown for an unlinked Excel
            _ => string.Empty
        };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Two-way bridge between a string property and a segmented RadioButton's IsChecked. Convert
/// returns true when the bound string equals the ConverterParameter; ConvertBack writes the
/// parameter back when the radio becomes checked (and is inert when it becomes unchecked).
/// </summary>
public sealed class StringMatchConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value as string, parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? (parameter ?? Binding.DoNothing) : Binding.DoNothing;
}

/// <summary>
/// Maps a bool to one of two strings via the ConverterParameter "trueText|falseText".
/// e.g. parameter "Loaded|Load" → "Loaded" when true, "Load" when false.
/// </summary>
public sealed class BoolToStringConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "|").Split('|');
        var b = value is bool v && v;
        return b ? parts[0] : (parts.Length > 1 ? parts[1] : string.Empty);
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is bool v && v;
        if (parameter is string s && s.Equals("invert", StringComparison.OrdinalIgnoreCase)) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
