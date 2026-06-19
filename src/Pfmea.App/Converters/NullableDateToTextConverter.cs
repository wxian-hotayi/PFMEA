using System;
using System.Globalization;
using System.Windows.Data;

namespace Pfmea.App.Converters;

/// <summary>A nullable date → "yyyy-MM-dd", or "Any" when null. Used by the Revision History date filter
/// buttons so an unset bound reads as "Any".</summary>
public sealed class NullableDateToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime d ? d.ToString("yyyy-MM-dd") : "Any";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
