using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.App.Views.Dialogs;
using Pfmea.Domain.Models;

namespace Pfmea.App.ViewModels;

public partial class CoverTabViewModel : ObservableObject
{
    public string Title { get; } = "Cover";

    public ObservableCollection<CoverFieldViewModel> Fields { get; } = new();

    [ObservableProperty] private CoverFieldViewModel? _selectedField;
    [ObservableProperty] private bool _hasCover;
    [ObservableProperty] private bool _isDirty;

    /// <summary>
    /// False when hosted inside the Model Creation window, where the cover is a pure draft editor and
    /// persistence happens via Save As Model (so the Apply Changes button is hidden).
    /// </summary>
    [ObservableProperty] private bool _showApplyControls = true;

    /// <summary>False for read-only hosts (the View Model window) — hides Edit/Add/Delete.</summary>
    [ObservableProperty] private bool _showEditControls = true;

    /// <summary>
    /// True when the user should be able to type the cover values directly (Model Creation window).
    /// In the Masterlist the values come from Excel and stay read-only.
    /// </summary>
    [ObservableProperty] private bool _allowValueEdit;

    /// <summary>Inverse of <see cref="AllowValueEdit"/>, bound by the value TextBox's IsReadOnly.</summary>
    public bool ValueIsReadOnly => !AllowValueEdit;

    partial void OnAllowValueEditChanged(bool value) => OnPropertyChanged(nameof(ValueIsReadOnly));

    private string _baselineJson = "[]";

    /// <summary>
    /// Raised when the user confirms Apply Changes; the host persists JSON + Excel and returns
    /// true only when the JSON save succeeded. The dirty baseline is reset only on success, so a
    /// failed save leaves the changes pending (Apply stays enabled) instead of looking saved.
    /// </summary>
    public event Func<bool>? OnSaveRequested;

    /// <summary>Set by the host VM; returns true when the linked xlsx is currently locked/open.</summary>
    public Func<bool>? IsXlsxLocked { get; set; }

    public IRelayCommand EditCommand         { get; }
    public IRelayCommand AddCommand          { get; }
    public IRelayCommand DeleteCommand       { get; }
    public IRelayCommand ApplyChangesCommand { get; }

    public CoverTabViewModel()
    {
        EditCommand         = new RelayCommand(BeginEdit,   () => SelectedField != null && !SelectedField.IsEditing);
        AddCommand          = new RelayCommand(AddField);
        DeleteCommand       = new RelayCommand(DeleteField, () => SelectedField != null && !SelectedField.IsEditing);
        ApplyChangesCommand = new RelayCommand(ApplyChanges, () => IsDirty);
    }

    partial void OnIsDirtyChanged(bool value) => ApplyChangesCommand.NotifyCanExecuteChanged();

    partial void OnSelectedFieldChanged(CoverFieldViewModel? oldValue, CoverFieldViewModel? newValue)
    {
        if (oldValue != null && oldValue.IsEditing)
        {
            CommitEdit(oldValue);
        }
        NotifyButtonStates();
    }

    private void NotifyButtonStates()
    {
        EditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private void RecomputeDirty() => IsDirty = SerializeFields() != _baselineJson;

    private string SerializeFields()
    {
        var snapshot = Fields.Select(f => new { f.Title, f.Value }).ToList();
        return JsonSerializer.Serialize(snapshot);
    }

    private void BeginEdit()
    {
        if (SelectedField == null) return;
        SelectedField.OriginalTitle = SelectedField.Title;
        SelectedField.IsEditing = true;
        NotifyButtonStates();
    }

    public void CommitEdit(CoverFieldViewModel field)
    {
        if (!field.IsEditing) return;
        field.IsEditing = false;
        NotifyButtonStates();
        RecomputeDirty();
    }

    public void CancelEdit(CoverFieldViewModel field)
    {
        if (!field.IsEditing) return;
        field.Title = field.OriginalTitle;
        field.IsEditing = false;
        NotifyButtonStates();
        RecomputeDirty();
    }

    private void AddField()
    {
        var dlgVm = new AddCoverRowDialogViewModel();
        var dlg = new AddCoverRowDialog
        {
            DataContext = dlgVm,
            Owner = Application.Current.MainWindow
        };
        dlgVm.OnRequestClose += dlg.Close;
        dlg.ShowDialog();

        if (dlgVm.DialogResult != true || string.IsNullOrWhiteSpace(dlgVm.ResultTitle))
            return;

        var newField = new CoverFieldViewModel
        {
            Title = dlgVm.ResultTitle,
            Value = null,
            OriginalTitle = dlgVm.ResultTitle,
            IsNew = false,
            IsEditing = false
        };
        Fields.Add(newField);
        SelectedField = newField;
        HasCover = true;
        RecomputeDirty();
    }

    private void DeleteField()
    {
        if (SelectedField == null) return;
        Fields.Remove(SelectedField);
        SelectedField = null;
        HasCover = Fields.Count > 0;
        RecomputeDirty();
    }

    private void ApplyChanges()
    {
        if (!IsDirty) return;

        if (IsXlsxLocked?.Invoke() == true)
        {
            MessageBox.Show(
                "The masterlist Excel file is currently open.\n" +
                "Please close the file before applying changes, then try again.",
                "Excel File Locked",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            "Apply cover page changes to JSON and the Excel file?",
            "Confirm Apply Changes",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK) return;

        // Only clear the dirty state if the host actually persisted the change. On failure the
        // edits stay pending and the host surfaces the reason via the status bar.
        var saved = OnSaveRequested?.Invoke() ?? false;
        if (!saved) return;

        _baselineJson = SerializeFields();
        RecomputeDirty();
    }

    public void Load(PfmeaCoverInfo? cover)
    {
        Fields.Clear();
        SelectedField = null;
        if (cover == null || cover.Fields.Count == 0)
        {
            HasCover = false;
            _baselineJson = SerializeFields();
            RecomputeDirty();
            return;
        }
        foreach (var f in cover.Fields)
        {
            Fields.Add(new CoverFieldViewModel { Title = f.Title, Value = f.Value });
        }
        HasCover = true;
        _baselineJson = SerializeFields();
        RecomputeDirty();
    }

    public void Clear()
    {
        Fields.Clear();
        SelectedField = null;
        HasCover = false;
        _baselineJson = SerializeFields();
        RecomputeDirty();
    }

    public PfmeaCoverInfo ToCoverInfo()
    {
        var info = new PfmeaCoverInfo();
        foreach (var vm in Fields)
        {
            info.Fields.Add(new CoverField { Title = vm.Title, Value = vm.Value });
        }
        return info;
    }
}

public partial class CoverFieldViewModel : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string? _value;
    [ObservableProperty] private bool _isEditing;

    public string OriginalTitle { get; set; } = string.Empty;
    public bool IsNew { get; set; }
}
