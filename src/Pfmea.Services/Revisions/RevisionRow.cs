namespace Pfmea.Services.Revisions;

/// <summary>A presentation-ready revision row for the history table. <see cref="IsCurrent"/> is true
/// for the latest (highest-numbered) revision so the UI can badge it "Current".</summary>
public sealed record RevisionRow(int Number, string RevisionLabel, string DateLabel, string StatusLabel, bool IsCurrent);
