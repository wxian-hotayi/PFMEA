using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Services.Revisions;

namespace Pfmea.App.ViewModels;

/// <summary>One row in the Revision History grid: the projected <see cref="RevisionRow"/> plus the
/// interactive state (tick, dim, cursor) driven by the view-model.</summary>
public partial class RevisionRowItem : ObservableObject
{
    public RevisionRow Row { get; }

    public int Number => Row.Number;
    public string RevisionLabel => Row.RevisionLabel;
    public string DateLabel => Row.DateLabel;
    public string StatusLabel => Row.StatusLabel;
    public bool IsCurrent => Row.IsCurrent;

    [ObservableProperty] private bool _isTicked;
    [ObservableProperty] private bool _isSelectable = true;
    [ObservableProperty] private bool _isCursor;

    public RevisionRowItem(RevisionRow row) => Row = row;

    /// <summary>Sets the tick state from the view-model, always re-raising the change notification (even
    /// when the value is unchanged) so the OneWay checkbox binding re-syncs to the model — this reverts a
    /// user click the selection cap rejected and clears ticks on a mode switch, without an imperative
    /// IsChecked assignment (which would clear the binding and leave the box stuck checked).</summary>
    public void SyncTicked(bool ticked)
    {
        if (IsTicked == ticked) OnPropertyChanged(nameof(IsTicked));
        else IsTicked = ticked;
    }
}
