namespace Pfmea.App.Views.Dialogs;

/// <summary>
/// Result of a staged "Apply Changes" round-trip back to the host, so the editing dialog can react
/// correctly: re-baseline on success, warn on failure, and stay quietly pending when the user
/// deliberately cancelled (e.g. declined the model-impact confirmation).
/// </summary>
public enum ApplyOutcome
{
    Applied,
    Failed,
    Cancelled
}
