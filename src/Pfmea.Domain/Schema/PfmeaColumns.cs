using Pfmea.Domain.Models;

namespace Pfmea.Domain.Schema;

/// <summary>One PFMEA column: its 1-based Excel position, the bound <see cref="PfmeaRow"/> property,
/// and typed get/set accessors. Records the mapping once so reader, writer, sync and the UI schema
/// all derive from the same list (a column added/moved here flows everywhere automatically).</summary>
public sealed record PfmeaColumn(
    int ExcelColumn,
    string Property,
    Func<PfmeaRow, string?> Get,
    Action<PfmeaRow, string?> Set);

/// <summary>
/// THE single source of truth for the PFMEA row column layout (Excel columns A..AI). Reader, writer,
/// sync field enumeration and the View/Detail dialog schema all project from <see cref="All"/>, so
/// inserting or reordering a column means changing this one list plus the <see cref="PfmeaRow"/>
/// property — never five parallel lists (which previously caused column-shift bugs).
/// </summary>
public static class PfmeaColumns
{
    // Structural anchors used by the reader's process-item grouping and the writer's per-row
    // fallbacks; kept as named constants so that logic reads clearly.
    public const int HeaderRow1 = 1;
    public const int HeaderRow2 = 2;
    public const int FirstDataRow = 3;
    public const int TagColumn = 1;             // A
    public const int ProcessItemCodeColumn = 2; // B
    public const int ProcessItemNameColumn = 3; // C

    public static readonly IReadOnlyList<PfmeaColumn> All = new[]
    {
        new PfmeaColumn(1,  nameof(PfmeaRow.Tag),                           r => r.Tag,                           (r, v) => r.Tag = v),
        new PfmeaColumn(2,  nameof(PfmeaRow.ProcessItemCode),               r => r.ProcessItemCode,               (r, v) => r.ProcessItemCode = v),
        new PfmeaColumn(3,  nameof(PfmeaRow.ProcessItemName),               r => r.ProcessItemName,               (r, v) => r.ProcessItemName = v),
        new PfmeaColumn(4,  nameof(PfmeaRow.ProcessStep),                   r => r.ProcessStep,                   (r, v) => r.ProcessStep = v),
        new PfmeaColumn(5,  nameof(PfmeaRow.ProcessWorkElement),            r => r.ProcessWorkElement,            (r, v) => r.ProcessWorkElement = v),
        new PfmeaColumn(6,  nameof(PfmeaRow.FunctionItemYourPlant),         r => r.FunctionItemYourPlant,         (r, v) => r.FunctionItemYourPlant = v),
        new PfmeaColumn(7,  nameof(PfmeaRow.FunctionItemShipToPlant),       r => r.FunctionItemShipToPlant,       (r, v) => r.FunctionItemShipToPlant = v),
        new PfmeaColumn(8,  nameof(PfmeaRow.FunctionItemEndUser),           r => r.FunctionItemEndUser,           (r, v) => r.FunctionItemEndUser = v),
        new PfmeaColumn(9,  nameof(PfmeaRow.FunctionStep),                  r => r.FunctionStep,                  (r, v) => r.FunctionStep = v),
        new PfmeaColumn(10, nameof(PfmeaRow.FunctionWorkElement),           r => r.FunctionWorkElement,           (r, v) => r.FunctionWorkElement = v),
        new PfmeaColumn(11, nameof(PfmeaRow.FailureEffect),                 r => r.FailureEffect,                 (r, v) => r.FailureEffect = v),
        new PfmeaColumn(12, nameof(PfmeaRow.FailureEffectSeverityHint),     r => r.FailureEffectSeverityHint,     (r, v) => r.FailureEffectSeverityHint = v),
        new PfmeaColumn(13, nameof(PfmeaRow.SeverityCurrent),              r => r.SeverityCurrent,               (r, v) => r.SeverityCurrent = v),
        new PfmeaColumn(14, nameof(PfmeaRow.FailureMode),                  r => r.FailureMode,                   (r, v) => r.FailureMode = v),
        new PfmeaColumn(15, nameof(PfmeaRow.FailureCause),                 r => r.FailureCause,                  (r, v) => r.FailureCause = v),
        new PfmeaColumn(16, nameof(PfmeaRow.PreventionControl),            r => r.PreventionControl,             (r, v) => r.PreventionControl = v),
        new PfmeaColumn(17, nameof(PfmeaRow.OccurrenceCurrent),           r => r.OccurrenceCurrent,             (r, v) => r.OccurrenceCurrent = v),
        new PfmeaColumn(18, nameof(PfmeaRow.DetectionControl),             r => r.DetectionControl,              (r, v) => r.DetectionControl = v),
        new PfmeaColumn(19, nameof(PfmeaRow.DetectionCurrent),            r => r.DetectionCurrent,              (r, v) => r.DetectionCurrent = v),
        new PfmeaColumn(20, nameof(PfmeaRow.PfmeaApCurrent),               r => r.PfmeaApCurrent,                (r, v) => r.PfmeaApCurrent = v),
        new PfmeaColumn(21, nameof(PfmeaRow.SpecialCharacteristicsCurrent),r => r.SpecialCharacteristicsCurrent, (r, v) => r.SpecialCharacteristicsCurrent = v),
        new PfmeaColumn(22, nameof(PfmeaRow.FilterCode),                   r => r.FilterCode,                    (r, v) => r.FilterCode = v),
        new PfmeaColumn(23, nameof(PfmeaRow.PreventiveAction),             r => r.PreventiveAction,              (r, v) => r.PreventiveAction = v),
        new PfmeaColumn(24, nameof(PfmeaRow.DetectionAction),             r => r.DetectionAction,               (r, v) => r.DetectionAction = v),
        new PfmeaColumn(25, nameof(PfmeaRow.ResponsiblePerson),           r => r.ResponsiblePerson,             (r, v) => r.ResponsiblePerson = v),
        new PfmeaColumn(26, nameof(PfmeaRow.TargetCompletionDate),        r => r.TargetCompletionDate,          (r, v) => r.TargetCompletionDate = v),
        new PfmeaColumn(27, nameof(PfmeaRow.Status),                       r => r.Status,                        (r, v) => r.Status = v),
        new PfmeaColumn(28, nameof(PfmeaRow.ActionTaken),                 r => r.ActionTaken,                   (r, v) => r.ActionTaken = v),
        new PfmeaColumn(29, nameof(PfmeaRow.CompletionDate),             r => r.CompletionDate,                (r, v) => r.CompletionDate = v),
        new PfmeaColumn(30, nameof(PfmeaRow.SeverityResult),             r => r.SeverityResult,                (r, v) => r.SeverityResult = v),
        new PfmeaColumn(31, nameof(PfmeaRow.OccurrenceResult),           r => r.OccurrenceResult,              (r, v) => r.OccurrenceResult = v),
        new PfmeaColumn(32, nameof(PfmeaRow.DetectionResult),            r => r.DetectionResult,               (r, v) => r.DetectionResult = v),
        new PfmeaColumn(33, nameof(PfmeaRow.SpecialCharacteristicsResult),r => r.SpecialCharacteristicsResult,  (r, v) => r.SpecialCharacteristicsResult = v),
        new PfmeaColumn(34, nameof(PfmeaRow.PfmeaApResult),               r => r.PfmeaApResult,                 (r, v) => r.PfmeaApResult = v),
        new PfmeaColumn(35, nameof(PfmeaRow.Remarks),                     r => r.Remarks,                       (r, v) => r.Remarks = v),
    };

    /// <summary>Number of Excel columns (A..AI) the PFMEA sheets occupy.</summary>
    public static int TotalColumns => All.Count;
}
