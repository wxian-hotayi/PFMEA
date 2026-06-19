namespace Pfmea.Domain.Models;

/// <summary>One Control-Plan row as it appears in the authoritative merged workbook's CP sheets
/// (16-col schema, 3-row header). Captured verbatim by the Phase-G rebaseline ingest into
/// <c>CP_*.json</c>; the full CP module (CRUD/UI/models) is deferred, so this is a data-preservation
/// shape only. <see cref="Customer"/> is the CP customer-SCOPE ("General" = all customers, or a
/// comma-list like "M,M1"), distinct from the single-customer tag on a PFMEA row.</summary>
public sealed class CpRow
{
    /// <summary>1-based source row in the workbook sheet — preserved for traceability back to Excel.</summary>
    public int SourceRowIndex { get; set; }

    /// <summary>Customer SCOPE: "General" (all customers) or a comma-delimited subset e.g. "M,M1".</summary>
    public string Customer { get; set; } = string.Empty;
    public string Remark { get; set; } = string.Empty;
    public string ProcessItemCode { get; set; } = string.Empty;
    public string ProcessItem { get; set; } = string.Empty;
    public string ProcessStep { get; set; } = string.Empty;
    public string Machine { get; set; } = string.Empty;
    public string CharacteristicProduct { get; set; } = string.Empty;
    public string CharacteristicProcess { get; set; } = string.Empty;
    public string SpecialCharClass { get; set; } = string.Empty;
    public string MethodSpecification { get; set; } = string.Empty;
    public string EvaluationTechnique { get; set; } = string.Empty;
    public string SampleSize { get; set; } = string.Empty;
    public string SampleFrequency { get; set; } = string.Empty;
    public string ControlMethod { get; set; } = string.Empty;
    public string ResponsibleParty { get; set; } = string.Empty;
    public string ReactionPlan { get; set; } = string.Empty;
}
