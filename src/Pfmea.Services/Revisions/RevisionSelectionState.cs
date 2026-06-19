namespace Pfmea.Services.Revisions;

/// <summary>
/// Pure selection rules for the Revision History window: the active mode (Compare caps ticks at 2,
/// Restore at 1), which revision numbers are ticked, and a cursor (the row whose cell was last
/// clicked, independent of ticks). No UI, no I/O — fully unit-tested.
/// </summary>
public sealed class RevisionSelectionState
{
    private readonly HashSet<int> _ticked = new();

    public RevisionMode Mode { get; private set; } = RevisionMode.Compare;
    public int? Cursor { get; private set; }

    /// <summary>Maximum ticks allowed in the current mode (2 for Compare, 1 for Restore).</summary>
    public int Cap => Mode == RevisionMode.Compare ? 2 : 1;

    /// <summary>Switches mode and clears the current tick selection (the cursor is left alone).</summary>
    public void SetMode(RevisionMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        _ticked.Clear();
    }

    public bool IsTicked(int number) => _ticked.Contains(number);

    /// <summary>A row is selectable if it is already ticked (so it can be unticked) or the cap has
    /// not yet been reached. Drives row dimming once the cap is hit.</summary>
    public bool IsSelectable(int number) => _ticked.Contains(number) || _ticked.Count < Cap;

    /// <summary>Toggles a tick, honouring the cap. Returns true if the selection actually changed
    /// (false = a tick was rejected because the cap is full).</summary>
    public bool Toggle(int number)
    {
        if (_ticked.Remove(number)) return true;
        if (_ticked.Count >= Cap) return false;
        _ticked.Add(number);
        return true;
    }

    public void SetCursor(int? number) => Cursor = number;

    public bool CanCompare => Mode == RevisionMode.Compare && _ticked.Count == 2;
    public bool CanRestore => Mode == RevisionMode.Restore && _ticked.Count == 1;
    public bool CanView => Cursor != null;

    /// <summary>Ticked numbers, newest (highest) first. Compare uses [0] as the left side.
    /// Returns a fresh snapshot on each call (not a live view).</summary>
    public IReadOnlyList<int> Selected => _ticked.OrderByDescending(n => n).ToList();
}
