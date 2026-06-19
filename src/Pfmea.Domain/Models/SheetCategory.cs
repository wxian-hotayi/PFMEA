namespace Pfmea.Domain.Models;

public enum SheetCategory
{
    Smt,
    Be,
    Shipping
}

public static class SheetCategoryExtensions
{
    public static string SheetName(this SheetCategory category) => category switch
    {
        SheetCategory.Smt      => "PFMEA (SMT)",
        SheetCategory.Be       => "PFMEA (BE)",
        SheetCategory.Shipping => "PFMEA (Shipping)",
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    public static SheetCategory? FromSheetName(string sheetName) => sheetName switch
    {
        "PFMEA (SMT)"      => SheetCategory.Smt,
        "PFMEA (BE)"       => SheetCategory.Be,
        "PFMEA (Shipping)" => SheetCategory.Shipping,
        _ => null
    };
}
