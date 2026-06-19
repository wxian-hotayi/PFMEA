namespace Pfmea.Services.Models;

/// <summary>Outcome of propagating a Masterlist change to the affected models.</summary>
/// <param name="Updated">Number of models successfully updated.</param>
/// <param name="Failures">Per-model failure messages ("ModelName: reason"), e.g. its xlsx was open.</param>
public sealed record ModelSyncSummary(int Updated, IReadOnlyList<string> Failures);
