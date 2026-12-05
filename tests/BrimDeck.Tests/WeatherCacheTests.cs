using BrimDeck.Core;

// 天气缓存：TTL 命中与过期、手动刷新的绕过层、同键并发只发一次、失败退回过期副本，以及历史用的 Cached 作用域。
static class WeatherCacheTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class HourlySource : IWeatherSource
    {
        public WeatherSourceInfo Info { get; } = new("test-hourly", "Test", [WeatherDomain.Hourly]);
        public List<HourPoint> Hours { get; set; } = [];
        public bool CanServe(City city, WeatherSettings settings) => true;
        public Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
            => Task.FromResult<WeatherPart?>(new WeatherPart { Hours = Hours });
    }

    private sealed class CurrentHourlySource : IWeatherSource
    {
        public WeatherSourceInfo Info { get; } = new("test-current-hourly", "Test", [WeatherDomain.Current, WeatherDomain.Hourly]);
        public List<HourPoint> Hours { get; set; } = [];
        public CurrentPart? Current { get; set; }
        public bool CanServe(City city, WeatherSettings settings) => true;
        public Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
            => Task.FromResult<WeatherPart?>(new WeatherPart { Hours = Hours, Current = Current?.Copy() });
    }

    public static async Task Run(Action<string, bool> check)
    {
        // 独立临时根目录：测试既不写正式缓存，也不依赖用户目录是否存在。
        string originalRoot = WeatherFiles.Root;
        string root = Path.Combine(Path.GetTempPath(), "brimdeck-weather-tests-" + Guid.NewGuid().ToString("N"));
        WeatherFiles.UseRoot(root);
        string ns = "test-" + Guid.NewGuid().ToString("N");
        try
        {
            // TTL 内第二次读取直接命中，不再调用 fetch。
            var now = new DateTimeOffset(2026, 1, 31, 23, 59, 59, TimeSpan.Zero);
            var clock = new FixedClock(now);
            Task<WeatherSnapshot> FetchWeather(City city, string sourceId) =>
                WeatherAggregator.FetchAsync(city, new(), sourceId, CancellationToken.None, null, clock);
            var previousSource = WeatherSources.All[0];
            var source = new HourlySource();
            try
            {
                WeatherSources.All[0] = source;
                var city = new City("Wuhan", 30.5, 114.3, "station") { TimeZoneId = "UTC" };
                var start = now.UtcDateTime;
                source.Hours = Enumerable.Range(0, 48).Select(i => new HourPoint
                {
                    Time = start.AddHours(i).ToString("yyyy-MM-ddTHH:00", System.Globalization.CultureInfo.InvariantCulture),
                    Temperature = i
                }).ToList();
                var firstForecast = await FetchWeather(city, source.Info.Id);
                var moved = city with { Latitude = 30.50001 };
                var saved = WeatherHourHistory.Read(WeatherHourHistory.Key(moved, source.Info.Id));
                check("Hourly history persists all 48 forecast points, and the snapshot keeps the 48 hours the source gives",
                    firstForecast.Hours.Length == 48 && saved.Count == 48);
                source.Hours = source.Hours.Skip(1).ToList();
                var refreshed = await FetchWeather(moved, source.Info.Id);
                check("Relocating the same district recovers the missing first hour from disk",
                    refreshed.Hours[0].Temperature == firstForecast.Hours[0].Temperature && refreshed.Hours[0].Temperature.HasValue);
                var laterNight = start.Date.AddDays(2).AddHours(21);
                source.Hours = [new HourPoint { Time = laterNight.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture), Code = 61 }];
                var extended = await FetchWeather(city, source.Info.Id);
                check("Daily night code can come from a forecast beyond the 24 visible hours",
                    extended.Days.Single(day => day.Date == WeatherClock.DateKey(laterNight)).NightCode == 61);
            }
            finally { WeatherSources.All[0] = previousSource; }

            // 逐小时从下一整点开始的来源（和风、小米）：当前小时用同一来源的实况补上；预报里的小时过去后仍留在本机历史。
            var sameSource = new CurrentHourlySource();
            try
            {
                WeatherSources.All[0] = sameSource;
                var city = new City("Hangzhou", 30.3, 120.2, "station-now") { TimeZoneId = "UTC" };
                var hourStart = now.UtcDateTime.Date.AddHours(now.Hour);
                string Key(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
                sameSource.Hours = Enumerable.Range(1, 48).Select(i => new HourPoint { Time = Key(hourStart.AddHours(i)), Temperature = i, Code = 1 }).ToList();
                sameSource.Current = new CurrentPart { ObservedAt = now, Temperature = 21, Code = 3 };
                var snapshot = await FetchWeather(city, sameSource.Info.Id);
                check("Current hour without a forecast takes the same source's current conditions",
                    snapshot.Hours[0].Time == Key(hourStart) && snapshot.Hours[0].Code == 3 && snapshot.Hours[0].Temperature == 21);

                var historyKey = WeatherHourHistory.Key(city, sameSource.Info.Id);
                var past = hourStart.AddHours(-5);
                WeatherHourHistory.Record(historyKey, [new HourPoint { Time = Key(past), Temperature = 9, Code = 2 }], Key(past));
                await FetchWeather(city, sameSource.Info.Id);
                var kept = WeatherHourHistory.Read(historyKey);
                check("Hour history keeps a forecast hour after it has passed, although the source's forecast reaches 48 hours ahead",
                    kept.TryGetValue(Key(past), out var pastHour) && pastHour.Code == 2);

                // 后台读取的实况只补历史里缺的小时，不替换已有的预报。
                var ahead = hourStart.AddHours(2);
                WeatherHourHistory.Fill(historyKey, new HourPoint { Time = Key(past), Temperature = 30, Code = 7 }, Key(hourStart));
                WeatherHourHistory.Fill(historyKey, new HourPoint { Time = Key(ahead), Temperature = 30, Code = 7 }, Key(hourStart));
                var filled = WeatherHourHistory.Read(historyKey);
                check("An observed hour does not replace a forecast already recorded for that hour",
                    filled[Key(past)].Code == 2 && filled[Key(ahead)].Code == 1);
                var gap = hourStart.AddHours(-2);
                WeatherHourHistory.Fill(historyKey, new HourPoint { Time = Key(gap), Temperature = 30, Code = 7 }, Key(gap));
                check("An observed hour fills an hour the history does not have",
                    WeatherHourHistory.Read(historyKey).TryGetValue(Key(gap), out var gapHour) && gapHour.Code == 7);

                sameSource.Current = new CurrentPart { ObservedAt = now.AddHours(-3), Temperature = 5, Code = 9 };
                var otherCity = city with { Name = "Ningbo", LocationId = "station-stale" };
                var oldReading = await FetchWeather(otherCity, sameSource.Info.Id);
                check("Current conditions older than an hour do not fill the current hour", !oldReading.Hours[0].HasData());
            }
            finally { WeatherSources.All[0] = previousSource; }

            int calls = 0;
            Task<string?> Fetch(CancellationToken _) { Interlocked.Increment(ref calls); return Task.FromResult<string?>("v1"); }
            var first = await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
            var second = await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
            check("Weather cache: a hit inside the TTL is served without fetching again", first == "v1" && second == "v1" && calls == 1);

            WeatherCache.ReleaseMemory();
            var reloaded = await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
            check("Weather cache: releasing memory preserves the disk TTL without another request", reloaded == first && calls == 1);

            // Fresh 只绕过「未过期直用」，退出后恢复缓存行为。
            calls = 0;
            using (WeatherCache.Fresh())
            {
                var bypassed = await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
                check("Weather cache: a manual refresh bypasses the TTL", bypassed == "v1" && calls == 1);
            }
            await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
            check("Weather cache: the bypass ends with its scope", calls == 1);

            // Cached 在 Fresh 内部临时归零：历史请求仍按 TTL 走缓存，退出后 Fresh 依旧有效。
            calls = 0;
            using (WeatherCache.Fresh())
            {
                using (WeatherCache.Cached())
                    await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
                check("Weather cache: Cached serves history from the TTL cache during a manual refresh", calls == 0);
                await WeatherCache.GetAsync(ns, "ttl", TimeSpan.FromMinutes(10), Fetch, CancellationToken.None);
                check("Weather cache: Cached restores the manual refresh when it ends", calls == 1);
            }

            // 同一键 8 个并发请求，闸门内只放一个 fetch 出去，其余复用它的结果。
            calls = 0;
            Task<string?> Slow(CancellationToken token) => Slowly();
            async Task<string?> Slowly()
            {
                Interlocked.Increment(ref calls);
                await Task.Delay(60);
                return "shared";
            }
            var concurrent = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                WeatherCache.GetAsync(ns, "single-flight", TimeSpan.FromMinutes(10), Slow, CancellationToken.None)));
            check("Weather cache: concurrent callers of one key make a single request",
                concurrent.All(value => value == "shared") && calls == 1);

            // 过期后 fetch 失败：按 allowStale 返回上一份数据，而不是 null。
            calls = 0;
            await WeatherCache.GetAsync(ns, "stale", TimeSpan.FromMinutes(10), _ =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult<string?>("old");
            }, CancellationToken.None);
            var stale = await WeatherCache.GetAsync(ns, "stale", TimeSpan.Zero, _ =>
            {
                Interlocked.Increment(ref calls);
                return Task.FromResult<string?>(null);
            }, CancellationToken.None);
            check("Weather cache: a failed refresh falls back to the expired copy", stale == "old" && calls == 2);
            var strict = await WeatherCache.GetAsync(ns, "stale", TimeSpan.Zero,
                _ => Task.FromResult<string?>(null), CancellationToken.None, allowStale: false);
            check("Weather cache: with stale copies disallowed a failed refresh returns nothing", strict is null && calls == 2);
            foreach (bool allowStale in new[] { true, false })
            {
                var fallback = await WeatherCache.GetAsync<string>(ns, "stale", TimeSpan.Zero,
                    _ => throw new System.Text.Json.JsonException(), CancellationToken.None, allowStale);
                check($"Invalid JSON respects stale policy {allowStale}", fallback == (allowStale ? "old" : null));
            }
            using (WeatherCache.Fresh())
            {
                var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                int requests = 0;
                Task<string?> ManualFetch(CancellationToken _) { requests++; return release.Task; }
                var leading = WeatherCache.GetAsync(ns, "parallel-refresh", TimeSpan.Zero, ManualFetch, CancellationToken.None);
                var waiting = WeatherCache.GetAsync(ns, "parallel-refresh", TimeSpan.Zero, ManualFetch, CancellationToken.None);
                release.SetResult("updated");
                var results = await Task.WhenAll(leading, waiting);
                check("Overlapping manual refreshes share a successful fetch", requests == 1 && results.All(value => value == "updated"));
            }
            check("City hierarchy levels are kept as returned", City.Compose("New York", "County", "New York") == "New York · County · New York");
        }
        finally
        {
            WeatherFiles.UseRoot(originalRoot);
            try { if (Directory.Exists(root)) Directory.Delete(root, true); }
            catch { }
        }
        // 海外地点的分钟降水与美国预警（WeatherAbroadTests.cs）随天气缓存的测试一起运行。
        await WeatherAbroadTests.Run(check);
        // 小米天气、中国天气网格点实况与“自动”按地点选来源（WeatherXiaomiTests.cs）。
        await WeatherXiaomiTests.Run(check);
    }
}
