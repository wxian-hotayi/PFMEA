namespace Pfmea.Domain.Models;

public class PfmeaRow
{
    public int SourceRowIndex { get; set; }

    /// <summary>Origin-customer tag (Phase G merge) — the Excel/serialization carrier for the owning
    /// item's <see cref="ProcessItem.Customer"/>. Invariant: row.Customer == owning item.Customer (kept by
    /// <c>PfmeaJson.EnsureCanonicalShape</c>). Distinct from <see cref="Tag"/> (General/Special).</summary>
    public string? Customer { get; set; }

    /// <summary>Free-form user remark from the merged workbook's "Remark" column (col B). Distinct from
    /// <see cref="Remarks"/> (the trailing PFMEA Remarks field). Preserved on load/save; not part of the
    /// canonical PfmeaColumns table, so it round-trips in JSON without changing the PFMEA grid/CRUD.</summary>
    public string? Remark { get; set; }

    public string? Tag { get; set; }

    public string? ProcessItemCode { get; set; }
    public string? ProcessItemName { get; set; }
    public string? ProcessStep { get; set; }
    public string? ProcessWorkElement { get; set; }

    public string? FunctionItemYourPlant { get; set; }
    public string? FunctionItemShipToPlant { get; set; }
    public string? FunctionItemEndUser { get; set; }
    public string? FunctionStep { get; set; }
    public string? FunctionWorkElement { get; set; }

    public string? FailureEffect { get; set; }
    public string? FailureEffectSeverityHint { get; set; }
    public string? SeverityCurrent { get; set; }
    public string? FailureMode { get; set; }
    public string? FailureCause { get; set; }
    public string? PreventionControl { get; set; }
    public string? OccurrenceCurrent { get; set; }
    public string? DetectionControl { get; set; }
    public string? DetectionCurrent { get; set; }
    public string? PfmeaApCurrent { get; set; }

    public string? SpecialCharacteristicsCurrent { get; set; }
    public string? FilterCode { get; set; }

    public string? PreventiveAction { get; set; }
    public string? DetectionAction { get; set; }
    public string? ResponsiblePerson { get; set; }
    public string? TargetCompletionDate { get; set; }
    public string? Status { get; set; }
    public string? ActionTaken { get; set; }
    public string? CompletionDate { get; set; }

    public string? SeverityResult { get; set; }
    public string? OccurrenceResult { get; set; }
    public string? DetectionResult { get; set; }
    public string? SpecialCharacteristicsResult { get; set; }
    public string? PfmeaApResult { get; set; }

    public string? Remarks { get; set; }
}
