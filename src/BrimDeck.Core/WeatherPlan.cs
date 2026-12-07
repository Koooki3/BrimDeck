namespace BrimDeck.Core;

// When the background weather reading reads, by the memory mode (the reader in the app uses these), and what a day of it costs:
// the requests counted on a simulated clock, not by waiting.
//   Smooth: every 10 minutes with QWeather, 15 with the others (Automatic, Open-Meteo); the weather page's whole data kept up to date when the page is on.
//   Balanced: every 15 minutes. Saver: every 30. Locating: every hour, every two in the saver mode.
public static class WeatherPlan
{
    public static TimeSpan Interval(MemoryMode mode, string source) => TimeSpan.FromMinutes(mode switch
    {
        MemoryMode.Smooth => source == HeFengSource.Id ? 10 : 15,
        MemoryMode.Saver => 30,
        _ => 15
    });

    // The background reading takes a cached answer as expired this long before it expires (WeatherCache.Ahead), more than a
    // request takes (the reading gives up after 40 seconds) and less than the shortest interval, so an answer kept as long as the
    // interval is asked for again on every pass, and one kept longer as before. It does not change the counts below, which
    // already take an answer kept exactly the interval as expired at the next pass.
    public static readonly TimeSpan Ahead = TimeSpan.FromMinutes(1);

    public static TimeSpan LocateEvery(MemoryMode mode) => TimeSpan.FromHours(mode == MemoryMode.Saver ? 2 : 1);

    // QWeather's requests and how long each answer is kept in the cache (WeatherSources.HeFeng): what the collapsed part and the
    // alerts need, and what only the page needs.
    private static readonly (string Name, TimeSpan Kept, bool Page)[] HeFengRequests =
    [
        ("current", TimeSpan.FromMinutes(10), false), ("warning", TimeSpan.FromMinutes(10), false), ("minutely", TimeSpan.FromMinutes(10), false),
        ("hourly", TimeSpan.FromMinutes(30), true), ("daily", TimeSpan.FromHours(2), true), ("air", TimeSpan.FromMinutes(30), true),
        ("air hours", TimeSpan.FromMinutes(30), true), ("indices", TimeSpan.FromHours(2), true), ("history", TimeSpan.FromHours(24), true)
    ];
    // A locating by Windows' position asks QWeather twice (the position, then the same in GCJ-02 for the mainland).
    private const int LocatingRequests = 2;

    // QWeather's requests in a day of the background reading with the collapsed part showing the weather and both alerts on, the
    // current location in use, and the page left closed: each pass asks for what is not still kept.
    public static int HeFengPerDay(MemoryMode mode, bool page = true)
    {
        var interval = Interval(mode, HeFengSource.Id);
        bool pageData = mode == MemoryMode.Smooth && page;
        var last = new Dictionary<string, TimeSpan>();
        var lastLocate = TimeSpan.MinValue;
        int count = 0;
        for (var now = TimeSpan.Zero; now < TimeSpan.FromDays(1); now += interval)
        {
            if (lastLocate == TimeSpan.MinValue || now - lastLocate >= LocateEvery(mode)) { count += LocatingRequests; lastLocate = now; }
            foreach (var (name, kept, onlyPage) in HeFengRequests)
            {
                if (onlyPage && !pageData) continue;
                if (last.TryGetValue(name, out var at) && now - at < kept) continue;
                last[name] = now;
                count++;
            }
        }
        return count;
    }
}
