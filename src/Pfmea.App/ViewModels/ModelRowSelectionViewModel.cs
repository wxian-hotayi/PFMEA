using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Domain.Models;

namespace Pfmea.App.ViewModels;

/// <summary>
/// One Masterlist row offered for inclusion in a model. All rows are mandatory and locked.
/// </summary>
public partial class ModelRowSelectionViewModel : ObservableObject
{
    public PfmeaRow Row { get; }

    /// <summary>True when the row is locked (mandatory, not user-removable). Currently always true.</summary>
    public bool IsLocked { get; }

    /// <summary>Checkbox is interactive only for non-locked rows (currently none).</summary>
    public bool IsSelectable => !IsLocked;

    [ObservableProperty] private bool _isIncluded;

    /// <summary>True when this row is the one currently picked for reordering (shows the ">" marker).
    /// Independent of inclusion — purely the Move Up/Down target.</summary>
    [ObservableProperty] private bool _isReorderSelected;

    public ModelRowSelectionViewModel(PfmeaRow row, bool isLocked, bool isIncluded)
    {
        Row = row;
        IsLocked = isLocked;
        IsIncluded = isIncluded;
    }
}
