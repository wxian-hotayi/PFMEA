using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.Services.Sync;

namespace Pfmea.App.ViewModels;

public partial class SyncReportDialogViewModel : ObservableObject
{
    public string Customer { get; }
    public ObservableCollection<FileDiffViewModel> Files { get; } = new();

    [ObservableProperty] private string _headline = string.Empty;
    [ObservableProperty] private bool _showOnlyMismatches = true;

    public bool? DialogResult { get; private set; }
    public IReadOnlyList<SyncDecision> Decisions =>
        Files.Select(f => new SyncDecision(f.XlsxRelativePath, f.SelectedDirection)).ToList();

    public IRelayCommand ConfirmCommand { get; }
    public IRelayCommand CancelCommand { get; }

    public SyncReportDialogViewModel(SyncReport report, bool defaultUseExcel, bool allowUseExcel = true)
    {
        Customer = report.Customer;
        foreach (var fd in report.FileDiffs)
        {
            // When the Excel may not be imported (models), default to UseJson; otherwise preserve the
            // caller's default (UseExcel for an empty/first sync, else Skip).
            var initial = !allowUseExcel
                ? SyncDirection.UseJson
                : (defaultUseExcel ? SyncDirection.UseExcel : SyncDirection.Skip);
            Files.Add(new FileDiffViewModel(fd, initial, allowUseExcel));
        }

        Headline = report.TotalMismatches == 0
            ? "Everything is in sync."
            : $"{report.TotalMismatches} field {(report.TotalMismatches == 1 ? "mismatch" : "mismatches")} found across {report.FileDiffs.Count} {(report.FileDiffs.Count == 1 ? "file" : "files")}.";

        ConfirmCommand = new RelayCommand(() => { DialogResult = true; OnRequestClose?.Invoke(); });
        CancelCommand  = new RelayCommand(() => { DialogResult = false; OnRequestClose?.Invoke(); });
    }

    public event Action? OnRequestClose;
}

public partial class FileDiffViewModel : ObservableObject
{
    public string XlsxRelativePath { get; }
    public string FileName { get; }
    public int Count { get; }
    public ObservableCollection<FieldDiff> Mismatches { get; }

    [ObservableProperty] private SyncDirection _selectedDirection;

    public bool IsUseJson
    {
        get => SelectedDirection == SyncDirection.UseJson;
        set { if (value) SelectedDirection = SyncDirection.UseJson; }
    }

    public bool IsUseExcel
    {
        get => SelectedDirection == SyncDirection.UseExcel;
        set { if (value) SelectedDirection = SyncDirection.UseExcel; }
    }

    public bool IsSkip
    {
        get => SelectedDirection == SyncDirection.Skip;
        set { if (value) SelectedDirection = SyncDirection.Skip; }
    }

    public bool AllowUseExcel { get; }

    public FileDiffViewModel(FileDiff fd, SyncDirection initialDirection, bool allowUseExcel = true)
    {
        XlsxRelativePath = fd.XlsxRelativePath;
        FileName = System.IO.Path.GetFileName(fd.XlsxRelativePath);
        Count = fd.Count;
        Mismatches = new ObservableCollection<FieldDiff>(fd.Mismatches);
        SelectedDirection = initialDirection;
        AllowUseExcel = allowUseExcel;
    }

    partial void OnSelectedDirectionChanged(SyncDirection value)
    {
        OnPropertyChanged(nameof(IsUseJson));
        OnPropertyChanged(nameof(IsUseExcel));
        OnPropertyChanged(nameof(IsSkip));
    }
}
