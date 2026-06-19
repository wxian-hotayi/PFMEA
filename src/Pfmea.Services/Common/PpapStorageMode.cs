namespace Pfmea.Services.Common;

/// <summary>
/// Detects which on-disk storage layout is active at the current root: the legacy per-customer layout, or
/// the migrated Phase-G "PPAP-centered" merged layout (marked by the presence of the single
/// <c>Masterlist.json</c>; no <c>.storage_version</c> sentinel is written or read). The app reads this to
/// choose its masterlist source. Until the merged store exists on the real tree, this stays
/// <see cref="IsMigrated"/> = false and all behaviour is unchanged.
/// </summary>
public sealed class PpapStorageMode
{
    private readonly PathContext _pathContext;

    public PpapStorageMode(PathContext pathContext) => _pathContext = pathContext;

    /// <summary>True once the merged layout exists (the single <c>Masterlist.json</c> is present).</summary>
    public bool IsMigrated => _pathContext.HasRoot && File.Exists(_pathContext.Ppap.MasterlistJsonPath);
}
