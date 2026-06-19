namespace Pfmea.Services.Common;

public sealed class PathContext
{
    private AppPaths? _paths;
    private PPAPStoragePaths? _ppap;

    public bool HasRoot => _paths != null;
    public string? RootFolder => _paths?.RootFolder;

    public AppPaths Paths => _paths
        ?? throw new InvalidOperationException("Root folder has not been set. Call SetRoot first.");

    /// <summary>Phase G target ("PPAP-centered") layout, built from the same root as <see cref="Paths"/>.
    /// New (merged-masterlist) code uses this; legacy/per-customer code keeps using <see cref="Paths"/>
    /// until the migration retires it.</summary>
    public PPAPStoragePaths Ppap => _ppap
        ?? throw new InvalidOperationException("Root folder has not been set. Call SetRoot first.");

    public event EventHandler? RootChanged;

    public void SetRoot(string rootFolder)
    {
        _paths = new AppPaths(rootFolder);
        _ppap = new PPAPStoragePaths(rootFolder);
        RootChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _paths = null;
        _ppap = null;
        RootChanged?.Invoke(this, EventArgs.Empty);
    }
}
