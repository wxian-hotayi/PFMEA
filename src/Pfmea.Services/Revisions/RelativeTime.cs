namespace Pfmea.Services.Revisions;

/// <summary>Formats a timestamp as a short, human-readable "time ago" string for the Revision History
/// list (e.g. "10m ago", "4h ago", "2d ago", "1mo 3d ago"). Months are approximated as 30 days.</summary>
public static class RelativeTime
{
    public static string Format(DateTimeOffset when, DateTimeOffset now)
    {
        var span = now - when;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;

        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";

        int days = (int)span.TotalDays;
        if (days < 30) return $"{days}d ago";

        int months = days / 30;
        int remDays = days % 30;
        return remDays > 0 ? $"{months}mo {remDays}d ago" : $"{months}mo ago";
    }
}
