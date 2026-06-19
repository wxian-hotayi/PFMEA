using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Pfmea.App.ViewModels;

public partial class AddCoverRowDialogViewModel : ObservableObject
{
    [ObservableProperty] private string _newTitle = string.Empty;

    public string ResultTitle { get; private set; } = string.Empty;
    public bool? DialogResult { get; private set; }

    public IRelayCommand ConfirmCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public event Action? OnRequestClose;

    public AddCoverRowDialogViewModel()
    {
        ConfirmCommand = new RelayCommand(Confirm, () => !string.IsNullOrWhiteSpace(NewTitle));
        CancelCommand = new RelayCommand(Cancel);
    }

    partial void OnNewTitleChanged(string value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
    }

    private void Confirm()
    {
        ResultTitle = NewTitle.Trim();
        DialogResult = true;
        OnRequestClose?.Invoke();
    }

    private void Cancel()
    {
        DialogResult = false;
        OnRequestClose?.Invoke();
    }
}
