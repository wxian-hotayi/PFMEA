namespace Pfmea.Services.Revisions;

/// <summary>Pure projection of revisions into table rows: newest first, optional inclusive date-range
/// filter, and label formatting. Date is rendered in the snapshot's own offset (deterministic).</summary>
public static class RevisionProjection
{
    public static IReadOnlyList<RevisionRow> Build(
        IReadOnlyList<RevisionInfo> revisions, DateTime? from, DateTime? to, DateTimeOffset now)
    {
        // "Current" = the highest-numbered revision across the FULL set, even if the date filter hides it.
        var currentNumber = revisions.Count > 0 ? revisions.Max(r => r.Number) : 0;

        var rows = new List<RevisionRow>();
        foreach (var info in revisions.OrderByDescending(r => r.Number))
        {
            var date = info.Date.Date; // wall date in the snapshot's own offset
            if (from != null && date < from.Value.Date) continue;
            if (to != null && date > to.Value.Date) continue;
            rows.Add(new RevisionRow(
                info.Number,
                $"Rev {info.Number:000}",
                info.Date.ToString("yyyy-MM-dd HH:mm"),
                RelativeTime.Format(info.Date, now),
                info.Number == currentNumber));
        }
        return rows;
    }
}
