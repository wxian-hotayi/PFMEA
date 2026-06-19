namespace Pfmea.Services.Revisions;

/// <summary>One listed revision: its sequence number, its date (from the snapshot's metadata), and
/// the snapshot file path.</summary>
public sealed record RevisionInfo(int Number, DateTimeOffset Date, string FilePath);
