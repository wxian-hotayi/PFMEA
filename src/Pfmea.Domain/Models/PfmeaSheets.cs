using System.Collections.Generic;

namespace Pfmea.Domain.Models;

/// <summary>
/// Single source of truth for the three PFMEA sheet identities. The string keys ("SMT" / "BE" /
/// "Shipping") are the canonical <see cref="PfmeaMasterList.Sheets"/> dictionary keys and the JSON
/// keys on disk — they must never change. <see cref="Categories"/> pairs each key with its
/// <see cref="SheetCategory"/> (whose <c>SheetName()</c> gives the Excel worksheet name).
/// </summary>
public static class PfmeaSheets
{
    /// <summary>The canonical sheet keys, in display/processing order.</summary>
    public static readonly IReadOnlyList<string> Keys = new[] { "SMT", "BE", "Shipping" };

    /// <summary>Each sheet key paired with its <see cref="SheetCategory"/>, in the same order as <see cref="Keys"/>.</summary>
    public static readonly IReadOnlyList<(string Key, SheetCategory Category)> Categories = new[]
    {
        ("SMT",      SheetCategory.Smt),
        ("BE",       SheetCategory.Be),
        ("Shipping", SheetCategory.Shipping)
    };
}
