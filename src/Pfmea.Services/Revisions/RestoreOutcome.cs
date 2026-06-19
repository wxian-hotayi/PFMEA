namespace Pfmea.Services.Revisions;

/// <summary>Result of a restore attempt. <see cref="Changed"/> is false when the chosen revision's
/// content already matched the live document (nothing was written); otherwise <see cref="NewRevisionNumber"/>
/// is the number of the new revision created by the restore.</summary>
public sealed record RestoreOutcome(bool Changed, int NewRevisionNumber);
