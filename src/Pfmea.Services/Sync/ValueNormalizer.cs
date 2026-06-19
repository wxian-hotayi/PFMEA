using System.Globalization;
using System.Text.RegularExpressions;

namespace Pfmea.Services.Sync;

public static class ValueNormalizer
{
    private static readonly Regex WhitespaceRun = new(@"\s+", RegexOptions.Compiled);
    private static readonly char[] InvisibleChars =
    {
        '​', // ZERO WIDTH SPACE
        '­', // SOFT HYPHEN
        '﻿', // ZERO WIDTH NO-BREAK SPACE
        '‌', // ZERO WIDTH NON-JOINER
        '‍', // ZERO WIDTH JOINER
        '⁠'  // WORD JOINER
    };

    public static string Normalize(string? value)
    {
        if (value == null) return string.Empty;
        var stripped = StripInvisible(value);
        var collapsed = WhitespaceRun.Replace(stripped, " ").Trim();
        return collapsed;
    }

    public static bool AreEquivalent(string? a, string? b)
    {
        var na = Normalize(a);
        var nb = Normalize(b);
        if (na.Length == 0 && nb.Length == 0) return true;
        if (TryParseDecimal(na, out var da) && TryParseDecimal(nb, out var db))
            return da == db;
        return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
    }

    private static string StripInvisible(string value)
    {
        if (!value.Any(c => InvisibleChars.Contains(c))) return value;
        var chars = value.Where(c => !InvisibleChars.Contains(c)).ToArray();
        return new string(chars);
    }

    private static bool TryParseDecimal(string s, out decimal d) =>
        decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out d);
}
