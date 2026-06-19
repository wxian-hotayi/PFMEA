using System.Linq;
using System.Windows.Media;
using Pfmea.Domain.Models;
using Pfmea.Domain.Schema;

namespace Pfmea.App.Views.Dialogs;

public enum PfmeaColumnKind
{
    /// <summary>Free multi-line text (default).</summary>
    Text,
    /// <summary>Read-only display column (not editable by the user).</summary>
    ReadOnly,
    /// <summary>Severity / Occurrence / Detection rating: a number 1-10 or a free-text "special remark".</summary>
    Scaling
}

internal sealed record PfmeaColumnDef(
    string Header,
    string Property,
    int ExcelColumn,
    Func<PfmeaRow, string?> Get,
    PfmeaColumnKind Kind = PfmeaColumnKind.Text);

/// <summary>
/// THE single ordered column schema for every Masterlist row-display UI (sheet grid, view/detail
/// dialogs, add-row form, compare, row-selection). It is the FULL Masterlist Excel header set in the
/// official Masterlist Excel order and hides nothing:
///   1. Process Item Code  2. Process Item  3. Process Step  4. Tag  5. Remark
///   6..N. every remaining <see cref="PfmeaColumns"/> data column (Process Work Element .. Remarks).
///
/// The structural mapping (value accessors + Excel position) for the PFMEA data columns is sourced
/// from the single canonical <see cref="PfmeaColumns"/> table; only the display header and editor
/// kind live here, and the headers are the exact Masterlist Excel column titles. Header colours are
/// NOT hard-coded — they are read from the actual xlsx header cells so the dialogs match Excel
/// exactly. Code/Name/Tag are <see cref="PfmeaColumnKind.ReadOnly"/>; Remark is editable text and is
/// bound to <see cref="PfmeaRow.Remark"/> (intentionally NOT part of <see cref="PfmeaColumns"/>, so
/// storage/serialization/Excel-writer/sync are unaffected).
/// </summary>
internal static class PfmeaColumnSchema
{
    /// <summary>Display header (exact Masterlist Excel title) + editor kind per row property.</summary>
    private static readonly Dictionary<string, (string Header, PfmeaColumnKind Kind)> UiMeta = new()
    {
        [nameof(PfmeaRow.ProcessStep)]                   = ("Process Step",                                                    PfmeaColumnKind.Text),
        [nameof(PfmeaRow.ProcessWorkElement)]            = ("Process Work Element",                                            PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FunctionItemYourPlant)]         = ("Function of the Process Item (Your Plant)",                       PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FunctionItemShipToPlant)]       = ("Function of the Process Item (Ship to Plant)",                    PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FunctionItemEndUser)]           = ("Function of the Process Item (End User)",                         PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FunctionStep)]                  = ("Function of the Process Step and Product Characteristics",        PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FunctionWorkElement)]           = ("Function of the Process Work Element and Process Characteristic", PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FailureEffect)]                 = ("Failure Effects (FE)",                                            PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FailureEffectSeverityHint)]     = ("Failure Effect Severity Hint",                                    PfmeaColumnKind.Text),
        [nameof(PfmeaRow.SeverityCurrent)]               = ("Severity (S) of FE",                                              PfmeaColumnKind.Scaling),
        [nameof(PfmeaRow.FailureMode)]                   = ("Failure Mode (FM) of the Process Step",                           PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FailureCause)]                  = ("Failure Cause (FC) of the Work Element",                          PfmeaColumnKind.Text),
        [nameof(PfmeaRow.PreventionControl)]             = ("Current Prevention Control (PC) of FC",                           PfmeaColumnKind.Text),
        [nameof(PfmeaRow.OccurrenceCurrent)]             = ("Occurence (O) of FC",                                             PfmeaColumnKind.Scaling),
        [nameof(PfmeaRow.DetectionControl)]              = ("Current Detection Control (DC) of FC or FM",                      PfmeaColumnKind.Text),
        [nameof(PfmeaRow.DetectionCurrent)]              = ("Detection (D) of FC/FM",                                          PfmeaColumnKind.Scaling),
        [nameof(PfmeaRow.PfmeaApCurrent)]                = ("PFMEA AP",                                                        PfmeaColumnKind.Text),
        [nameof(PfmeaRow.SpecialCharacteristicsCurrent)] = ("Special Characteristics",                                         PfmeaColumnKind.Text),
        [nameof(PfmeaRow.FilterCode)]                    = ("Filter Code (Optional)",                                          PfmeaColumnKind.Text),
        [nameof(PfmeaRow.PreventiveAction)]              = ("Preventive Action",                                               PfmeaColumnKind.Text),
        [nameof(PfmeaRow.DetectionAction)]               = ("Detection Action",                                                PfmeaColumnKind.Text),
        [nameof(PfmeaRow.ResponsiblePerson)]             = ("Responsible Person's Name",                                       PfmeaColumnKind.Text),
        [nameof(PfmeaRow.TargetCompletionDate)]          = ("Target Completion Date",                                          PfmeaColumnKind.Text),
        [nameof(PfmeaRow.Status)]                        = ("Status",                                                          PfmeaColumnKind.Text),
        [nameof(PfmeaRow.ActionTaken)]                   = ("Action Taken with Pointer to Evidence",                           PfmeaColumnKind.Text),
        [nameof(PfmeaRow.CompletionDate)]                = ("Completion Date",                                                 PfmeaColumnKind.Text),
        [nameof(PfmeaRow.SeverityResult)]                = ("Severity (S)",                                                    PfmeaColumnKind.Scaling),
        [nameof(PfmeaRow.OccurrenceResult)]              = ("Occurence (O)",                                                   PfmeaColumnKind.Scaling),
        [nameof(PfmeaRow.DetectionResult)]               = ("Detection (D)",                                                   PfmeaColumnKind.Scaling),
        [nameof(PfmeaRow.SpecialCharacteristicsResult)]  = ("Special Characteristics",                                         PfmeaColumnKind.Text),
        [nameof(PfmeaRow.PfmeaApResult)]                 = ("PFMEA AP",                                                        PfmeaColumnKind.Text),
        [nameof(PfmeaRow.Remarks)]                       = ("Remarks",                                                         PfmeaColumnKind.Text),
    };

    /// <summary>
    /// THE one ordered column schema = the full Masterlist Excel header in the official Masterlist
    /// Excel order, reused by every Masterlist row-display view. Nothing is filtered out. Order:
    ///   1. Process Item Code (ReadOnly, from <see cref="PfmeaColumns"/>)
    ///   2. Process Item      (ReadOnly, from <see cref="PfmeaColumns"/>)
    ///   3. Process Step      (from <see cref="PfmeaColumns"/>)
    ///   4. Tag               (col A, ReadOnly — shows the owning item's customer)
    ///   5. Remark            (EDITABLE text — UI-only, bound to <see cref="PfmeaRow.Remark"/>)
    ///   6..N. Every remaining canonical PFMEA data column (Process Work Element .. Remarks) in Excel order.
    /// </summary>
    public static readonly PfmeaColumnDef[] AllColumns = BuildAllColumns();

    private static PfmeaColumnDef[] BuildAllColumns()
    {
        var list = new List<PfmeaColumnDef>();

        // Pulls a canonical PFMEA data column (value accessors + Excel position) by its Excel column.
        PfmeaColumnDef Canonical(int excelColumn, string header, PfmeaColumnKind kind)
        {
            var col = PfmeaColumns.All.First(c => c.ExcelColumn == excelColumn);
            return new PfmeaColumnDef(header, col.Property, col.ExcelColumn, col.Get, kind);
        }

        var stepMeta = UiMeta[nameof(PfmeaRow.ProcessStep)];

        // Masterlist Excel header order — the front block is fixed to the Excel sequence:
        //   1. Process Item Code   2. Process Item   3. Process Step   4. Tag   5. Remark
        // 1. Process Item Code — read-only key column (from the canonical table).
        list.Add(Canonical(PfmeaColumns.ProcessItemCodeColumn, "Process Item Code", PfmeaColumnKind.ReadOnly));
        // 2. Process Item (name) — read-only key column (from the canonical table).
        list.Add(Canonical(PfmeaColumns.ProcessItemNameColumn, "Process Item", PfmeaColumnKind.ReadOnly));
        // 3. Process Step — first data column in the Masterlist Excel.
        list.Add(Canonical(4, stepMeta.Header, stepMeta.Kind));
        // 4. Tag — Excel col A; read-only display of the owning item's customer.
        list.Add(new PfmeaColumnDef("Tag", nameof(PfmeaRow.Customer),
            PfmeaColumns.TagColumn, r => r.Customer, PfmeaColumnKind.ReadOnly));
        // 5. Remark — EDITABLE, UI-only (NOT in PfmeaColumns; bound to PfmeaRow.Remark, round-trips in
        //    JSON, never written to the PFMEA grid by the writer).
        list.Add(new PfmeaColumnDef("Remark", nameof(PfmeaRow.Remark),
            PfmeaColumns.ProcessItemCodeColumn, r => r.Remark, PfmeaColumnKind.Text));

        // 6..N. The remaining canonical PFMEA data columns (Excel cols 5..35), in Excel order. Tag(1),
        //       Code(2), Name(3) and Process Step(4) are placed explicitly above, so exclude them.
        foreach (var c in PfmeaColumns.All
                     .Where(c => c.ExcelColumn != PfmeaColumns.TagColumn
                              && c.ExcelColumn != PfmeaColumns.ProcessItemCodeColumn
                              && c.ExcelColumn != PfmeaColumns.ProcessItemNameColumn
                              && c.Property != nameof(PfmeaRow.ProcessStep))
                     .OrderBy(c => c.ExcelColumn))
        {
            // Fall back gracefully if a new canonical column has no UI metadata yet.
            var meta = UiMeta.TryGetValue(c.Property, out var m) ? m : (c.Property, PfmeaColumnKind.Text);
            list.Add(new PfmeaColumnDef(meta.Item1, c.Property, c.ExcelColumn, c.Get, meta.Item2));
        }

        return list.ToArray();
    }

    /// <summary>
    /// Every Masterlist row-display view renders from this. Repointed to <see cref="AllColumns"/> so
    /// all columns are shown everywhere; there is no separate filtered list that hides columns.
    /// </summary>
    public static PfmeaColumnDef[] Columns => AllColumns;

    /// <summary>Inclusive rating bounds for the scaling (S/O/D) columns.</summary>
    public const int ScalingMin = 1;
    public const int ScalingMax = 10;

    /// <summary>Background used when the xlsx header cell had no readable fill.</summary>
    public static readonly Color FallbackHeaderBackground = Color.FromRgb(0xEC, 0xEC, 0xEC);
    public static readonly Color HeaderText   = Color.FromRgb(0x20, 0x26, 0x35);
    public static readonly Color HeaderBorder = Color.FromRgb(0xB8, 0xBE, 0xC8);

    private static readonly Dictionary<string, Action<PfmeaRow, string?>> Setters = BuildSetters();

    private static Dictionary<string, Action<PfmeaRow, string?>> BuildSetters()
    {
        var setters = PfmeaColumns.All.ToDictionary(c => c.Property, c => c.Set);
        // Remark is a UI-only schema column (NOT in PfmeaColumns); add its setter so the editor can
        // write it back. Customer/Code/Name are ReadOnly and have no editor, so they need no setter.
        setters[nameof(PfmeaRow.Remark)] = (r, v) => r.Remark = v;
        return setters;
    }

    /// <summary>Writes a column value back onto a row by property name, via the canonical setter
    /// (plus the UI-only Remark setter). Read-only columns have no setter and are a no-op.</summary>
    public static void SetValue(PfmeaRow row, string property, string? value)
    {
        if (Setters.TryGetValue(property, out var set)) set(row, value);
    }

    /// <summary>Stable key used to group columns: equal colour tokens (or both empty) = same group.</summary>
    public static string ColorKey(string? colorToken) =>
        string.IsNullOrEmpty(colorToken) ? "(none)" : colorToken;

    /// <summary>Resolves the colour token for a schema column from the per-sheet header colours (Excel column order).</summary>
    public static string? ColorFor(int schemaIndex, IReadOnlyList<string?>? sheetHeaderColors)
    {
        if (sheetHeaderColors == null) return null;
        var excelCol = Columns[schemaIndex].ExcelColumn; // 1-based
        var idx = excelCol - 1;
        return idx >= 0 && idx < sheetHeaderColors.Count ? sheetHeaderColors[idx] : null;
    }

    public static Brush HeaderBrush(string? colorToken)
    {
        if (!string.IsNullOrEmpty(colorToken) && colorToken.StartsWith('#'))
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(colorToken);
                return new SolidColorBrush(c);
            }
            catch
            {
                // fall through to fallback
            }
        }
        return new SolidColorBrush(FallbackHeaderBackground);
    }
}
