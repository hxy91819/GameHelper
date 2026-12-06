namespace GameHelper.Desktop;

/// <summary>Pure console library selection and launch lifecycle decisions.</summary>
internal static class ConsoleModePolicy
{
    internal readonly record struct Entry(string Key, DateTimeOffset? LastPlayed, bool Completed, string Support, bool? Manual);
    internal static IEnumerable<Entry> Select(IEnumerable<Entry> entries, int tab, TimeProvider clock) =>
        Select(entries.Select(static entry => (entry, entry)), tab, clock);

    internal static IEnumerable<T> Select<T>(IEnumerable<(T Item, Entry Entry)> rows, int tab, TimeProvider clock)
    {
        var recentSince = tab == 1 ? clock.GetUtcNow().AddDays(-30) : DateTimeOffset.MinValue;
        return rows.Where(row => tab switch
        {
            1 => row.Entry.LastPlayed >= recentSince,
            2 => !row.Entry.Completed,
            3 => row.Entry.Manual == true || (row.Entry.Manual is null && row.Entry.Support == "full"),
            _ => true
        }).OrderByDescending(row => row.Entry.LastPlayed)
            .ThenBy(row => row.Entry.Key, StringComparer.Ordinal)
            .Select(row => row.Item);
    }
    internal static bool RequiresLaunchConfirmation(bool? manualSupport) => manualSupport == false;
    internal static bool Restore(bool launchedHere, bool observedRunning, bool running) => launchedHere && observedRunning && !running;
}
