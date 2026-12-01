using System.Globalization;
using BrimDeck.Core;

// 海外地点的两项数据：Open-Meteo 区域模型的每 15 分钟降水，美国国家气象局的预警。
// 用 2026-11-30 录下的真实返回（Fixtures/openmeteo-minutely-*.json、nws-alerts-*.json），不联网；请求由替身代答并计数。
static class WeatherAbroadTests
{
    private sealed class CurrentOnly : IWeatherSource
    {
        public WeatherSourceInfo Info { get; } = new("test-current", "Test", [WeatherDomain.Current]);
        public bool CanServe(City city, WeatherSettings settings) => true;
        public Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
            => Task.FromResult<WeatherPart?>(new WeatherPart { Current = new CurrentPart { Temperature = 7 } });
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static async Task Run(Action<string, bool> check)
    {
        string originalRoot = WeatherFiles.Root;
        string root = Path.Combine(Path.GetTempPath(), "brimdeck-weather-abroad-" + Guid.NewGuid().ToString("N"));
        WeatherFiles.UseRoot(root);
        var minuteGet = OpenMeteoMinutes.Get;
        var nwsGet = NwsSource.Get;
        var previousSource = WeatherSources.All[0];
        try
        {
            Minutes(check);
            await MinuteMemory(check);
            Alerts(check);
            await AlertRequests(check);
            Owners(check);
            await Together(check);
        }
        finally
        {
            OpenMeteoMinutes.Get = minuteGet;
            NwsSource.Get = nwsGet;
            WeatherSources.All[0] = previousSource;
            WeatherCache.ReleaseMemory();
            WeatherFiles.UseRoot(originalRoot);
            try { if (Directory.Exists(root)) Directory.Delete(root, true); }
            catch { }
        }

        // 试探请求的模型选择与 15 分钟数据的解析。
        static void Minutes(Action<string, bool> check)
        {
            check("Open-Meteo probe: Seattle's answer names ncep_rrfs_north_america, and best_match alone is not taken",
                OpenMeteoMinutes.PickModel(Fixture("openmeteo-minutely-seattle-probe.json")) == "ncep_rrfs_north_america");
            check("Open-Meteo probe: with two regional models (Berlin) the first in order, icon_d2, is taken",
                OpenMeteoMinutes.PickModel(Fixture("openmeteo-minutely-berlin-probe.json")) == "icon_d2");
            check("Open-Meteo probe: Tokyo, with only the unsuffixed best_match left, has no regional model",
                OpenMeteoMinutes.PickModel(Fixture("openmeteo-minutely-tokyo-probe.json")) == OpenMeteoMinutes.NoModel);
            check("Open-Meteo probe: an answer that is not JSON is not remembered", OpenMeteoMinutes.PickModel("<html>") is null);

            string seattle = Fixture("openmeteo-minutely-seattle.json");
            var now = DateTimeOffset.Parse("2026-11-30T07:33:00-08:00", CultureInfo.InvariantCulture);
            var points = OpenMeteoMinutes.Parse(seattle, "precipitation", now)!;
            check("15-minute precipitation: eight points of 15 minutes from the interval holding now, each starting 15 minutes before its stamp",
                points.Count == 8 && points.All(point => point.SpanMinutes == 15)
                && points[0].Time == "2026-11-30T07:30-08:00" && points[0].Precip == 0.20
                && points[7].Time == "2026-11-30T09:15-08:00" && points[7].Precip == 0.50);
            var city = new WeatherSnapshot { TimeZoneId = "America/Los_Angeles" };
            check("15-minute precipitation: the times carry their offset, so the city's clock reads them unchanged",
                WeatherClock.MinuteAt(city, points[0].Time) == DateTimeOffset.Parse("2026-11-30T15:30:00Z", CultureInfo.InvariantCulture));
            var later = OpenMeteoMinutes.Parse(seattle, "precipitation", now.AddMinutes(14))!;
            check("15-minute precipitation: a body kept 14 minutes in the cache still gives eight points from now",
                later.Count == 8 && later[0].Time == "2026-11-30T07:45-08:00");
            check("15-minute precipitation: a body without the field gives nothing",
                OpenMeteoMinutes.Parse(Fixture("openmeteo-minutely-tokyo-400.json"), "precipitation", now) is null);
        }

        // 模型按地点记住：跨重启（只留磁盘）与手动刷新都不重新试探；记住的模型返回 400 时才重新试探。
        static async Task MinuteMemory(Action<string, bool> check)
        {
            var now = DateTimeOffset.Parse("2026-11-30T07:33:00-08:00", CultureInfo.InvariantCulture);
            int probes = 0, bodies = 0;
            bool covered = true;
            OpenMeteoMinutes.Get = (url, _) =>
            {
                if (url.Contains("best_match", StringComparison.Ordinal))
                {
                    probes++;
                    return Task.FromResult(covered ? new HttpResult(Fixture("openmeteo-minutely-seattle-probe.json"), 200) : new HttpResult(Fixture("openmeteo-minutely-tokyo-probe.json"), 200));
                }
                bodies++;
                return Task.FromResult(covered && url.Contains("models=ncep_rrfs_north_america", StringComparison.Ordinal)
                    ? new HttpResult(Fixture("openmeteo-minutely-seattle.json"), 200) : new HttpResult(null, 400));
            };
            var seattle = new City("Seattle · Washington · United States", 47.61, -122.33) { CountryCode = "US", TimeZoneId = "America/Los_Angeles" };
            var first = await OpenMeteoMinutes.FetchAsync(seattle, () => now, CancellationToken.None);
            check("Seattle: one probe and one request for the model it named give eight 15-minute points",
                probes == 1 && bodies == 1 && first is { Count: 8 } && first[0].Precip == 0.20);
            await OpenMeteoMinutes.FetchAsync(seattle, () => now, CancellationToken.None);
            check("Seattle again within 15 minutes: both answers come from the cache", probes == 1 && bodies == 1);
            WeatherCache.ReleaseMemory();
            using (WeatherCache.Fresh())
                await OpenMeteoMinutes.FetchAsync(seattle, () => now, CancellationToken.None);
            check("After a restart, a manual refresh asks for the minutes again but not which model", probes == 1 && bodies == 2);

            var tokyo = new City("东京 · 东京都 · 日本", 35.68, 139.69) { CountryCode = "JP", TimeZoneId = "Asia/Tokyo" };
            OpenMeteoMinutes.Get = (url, _) => { probes++; return Task.FromResult(new HttpResult(null, 400)); };
            probes = 0;
            var none = await OpenMeteoMinutes.FetchAsync(tokyo, () => now, CancellationToken.None);
            WeatherCache.ReleaseMemory();
            using (WeatherCache.Fresh())
                await OpenMeteoMinutes.FetchAsync(tokyo, () => now, CancellationToken.None);
            check("Tokyo: a 400 to the probe is remembered as no model, so no minutes and no second request, even after a restart and a manual refresh",
                none is null && probes == 1);

            // 记住的模型不再覆盖这个地点：400 后重新试探，这次三个都没有。
            probes = 0; bodies = 0; covered = false;
            OpenMeteoMinutes.Get = (url, _) =>
            {
                if (url.Contains("best_match", StringComparison.Ordinal)) { probes++; return Task.FromResult(new HttpResult(Fixture("openmeteo-minutely-tokyo-probe.json"), 200)); }
                bodies++;
                return Task.FromResult(new HttpResult(null, 400));
            };
            using (WeatherCache.Fresh())
                first = await OpenMeteoMinutes.FetchAsync(seattle, () => now, CancellationToken.None);
            await OpenMeteoMinutes.FetchAsync(seattle, () => now.AddMinutes(20), CancellationToken.None);
            check("A remembered model that answers 400 is probed again once; no model now means no minutes and no more requests",
                first is null && probes == 1 && bodies == 1);
        }

        // 预警的字段对应。
        static void Alerts(Action<string, bool> check)
        {
            var warnings = NwsSource.Parse(Fixture("nws-alerts-seattle.json"))!;
            var wind = warnings.Single(item => item.Title == "Wind Advisory");
            var flood = warnings.Single(item => item.Title == "Coastal Flood Warning");
            check("NWS: Seattle's two warnings, named by event, with the severity in lower case",
                warnings.Count == 2 && wind.Level == "moderate" && flood.Level == "severe");
            check("NWS: the number, sender, issue time, text and instruction are kept as sent",
                wind.Id == "urn:oid:2.49.0.1.840.0.d76dff9e41e0264d7264b36d6f1f8de90b6b339e.002.1" && wind.Sender == "NWS Seattle WA"
                && wind.IssuedAt == DateTimeOffset.Parse("2026-11-30T02:54:00-08:00", CultureInfo.InvariantCulture)
                && wind.Text.StartsWith("* WHAT...South winds 20 to 30 mph", StringComparison.Ordinal) && wind.Text.Contains("\n\n* WHERE", StringComparison.Ordinal)
                && wind.Instruction.StartsWith("Winds this strong can make driving difficult, especially for high\nprofile", StringComparison.Ordinal));
            check("NWS: a warning ends at ends (22:00), not at expires (11:00), which is only the message's own lifetime",
                wind.ExpireTime == DateTimeOffset.Parse("2026-11-30T22:00:00-08:00", CultureInfo.InvariantCulture)
                && flood.ExpireTime == DateTimeOffset.Parse("2026-11-30T13:00:00-08:00", CultureInfo.InvariantCulture));

            const string made = """
                { "type": "FeatureCollection", "features": [
                  { "properties": { "id": "a", "event": "Special Weather Statement", "severity": "Unknown", "status": "Actual", "messageType": "Alert",
                      "sent": "2026-11-30T05:00:00-08:00", "expires": "2026-11-30T09:00:00-08:00", "ends": null, "instruction": null } },
                  { "properties": { "id": "b", "event": "Test Message", "severity": "Minor", "status": "Test", "messageType": "Alert" } },
                  { "properties": { "id": "c", "event": "Wind Advisory", "severity": "Moderate", "status": "Actual", "messageType": "Cancel" } }
                ] }
                """;
            var odd = NwsSource.Parse(made)!;
            check("NWS: Unknown severity counts as minor, a warning without ends lasts until expires, and tests and cancellations are left out",
                odd.Count == 1 && odd[0].Level == "minor" && odd[0].Instruction == ""
                && odd[0].ExpireTime == DateTimeOffset.Parse("2026-11-30T09:00:00-08:00", CultureInfo.InvariantCulture));
            check("NWS: no features is a valid answer with no warnings; another kind of body is no answer",
                NwsSource.Parse("""{ "type": "FeatureCollection", "features": [] }""") is { Count: 0 }
                && NwsSource.Parse(Fixture("nws-alerts-tokyo.json")) is null && NwsSource.Parse("not json") is null);
        }

        // 只对美国的地点请求；没有国家代码的地点按第一次的回答记住。
        static async Task AlertRequests(Action<string, bool> check)
        {
            var source = new NwsSource();
            var settings = new WeatherSettings();
            int requests = 0;
            string? sentUrl = null;
            NwsSource.Get = (url, _) => { requests++; sentUrl = url; return Task.FromResult(new HttpResult(Fixture("nws-alerts-seattle.json"), 200)); };
            var seattle = new City("Seattle · Washington · United States", 47.6062, -122.3321) { CountryCode = "US" };
            var part = await source.FetchAsync(seattle, settings, [WeatherDomain.Warning], CancellationToken.None);
            await source.FetchAsync(seattle, settings, [WeatherDomain.Warning], CancellationToken.None);
            check("NWS: a US place is asked by its point once in ten minutes, and gives its warnings",
                part?.Warnings is { Count: 2 } && requests == 1 && sentUrl == "https://api.weather.gov/alerts/active?point=47.6062,-122.3321");

            requests = 0;
            var tokyo = new City("东京 · 东京都 · 日本", 35.68, 139.69) { CountryCode = "JP" };
            var china = new City("杭州 · 浙江省 · 中国", 30.27, 120.15);
            check("NWS: places known to be outside the United States are not served and not asked",
                !source.CanServe(tokyo, settings) && !source.CanServe(china, settings)
                && await source.FetchAsync(tokyo, settings, [WeatherDomain.Warning], CancellationToken.None) is null && requests == 0);
            check("NWS: a place named in the United States without a country code is served",
                NwsSource.InUnitedStates(new City("Seattle · Washington · United States", 47.6, -122.3)) == true
                && NwsSource.InUnitedStates(new City("西雅图 · 华盛顿州 · 美国", 47.6, -122.3)) == true
                && NwsSource.InUnitedStates(new City("当前位置", 43.65, -79.38)) is null);

            // 没有国家代码、坐标在美国的大致范围以外（中文搜到的伦敦、东京）：不发给 NWS。
            NwsSource.Get = (url, _) => { requests++; return Task.FromResult(new HttpResult(null, 400)); };
            requests = 0;
            var london = new City("伦敦 · 英格兰 · 英国", 51.51, -0.13);
            var tokyoByName = new City("东京 · 东京都 · 日本", 35.68, 139.69);
            check("NWS: London and Tokyo without a country code are outside the United States' range and not asked",
                NwsSource.InUnitedStates(london) == false && NwsSource.InUnitedStates(tokyoByName) == false
                && await source.FetchAsync(london, settings, [WeatherDomain.Warning], CancellationToken.None) is null
                && await source.FetchAsync(tokyoByName, settings, [WeatherDomain.Warning], CancellationToken.None) is null && requests == 0);
            check("NWS: the range takes in the mainland, Alaska (both sides of 180°) and Hawaii",
                NwsSource.NearUnitedStates(40.71, -74.01) && NwsSource.NearUnitedStates(61.22, -149.90) && NwsSource.NearUnitedStates(52.9, 173.2)
                && NwsSource.NearUnitedStates(21.31, -157.86) && !NwsSource.NearUnitedStates(19.43, -99.13) && !NwsSource.NearUnitedStates(-33.87, 151.21));

            // 在范围内但不在美国（多伦多）：请求一次，400 记住。
            var unknown = new City("当前位置", 43.65, -79.38);
            var outside = await source.FetchAsync(unknown, settings, [WeatherDomain.Warning], CancellationToken.None);
            WeatherCache.ReleaseMemory();
            using (WeatherCache.Fresh())
                await source.FetchAsync(unknown, settings, [WeatherDomain.Warning], CancellationToken.None);
            check("NWS: a place without a country code that answers 400 (out of bounds) is remembered and not asked again",
                outside is null && requests == 1);

            NwsSource.Get = (url, _) => { requests++; return Task.FromResult(new HttpResult(Fixture("nws-alerts-seattle.json"), 200)); };
            requests = 0;
            var inside = await source.FetchAsync(new City("当前位置", 47.65, -122.30), settings, [WeatherDomain.Warning], CancellationToken.None);
            check("NWS: a place without a country code that answers 200 gets its warnings", inside?.Warnings is { Count: 2 } && requests == 2);
        }

        // 每个域交给谁。
        static void Owners(Action<string, bool> check)
        {
            var settings = new WeatherSettings();
            var us = new City("Seattle · Washington · United States", 47.61, -122.33) { CountryCode = "US" };
            var japan = new City("东京 · 东京都 · 日本", 35.68, 139.69) { CountryCode = "JP" };
            var unknown = new City("当前位置", 43.65, -79.38);
            var london = new City("伦敦 · 英格兰 · 英国", 51.51, -0.13);
            var china = new City("杭州 · 浙江省 · 中国", 30.27, 120.15) { CountryCode = "CN" };
            check("Owners: with Open-Meteo, a US place takes its weather and minutes from Open-Meteo and its warnings from NWS",
                WeatherSources.Owner(WeatherDomain.Warning, us, settings, "openmeteo")?.Info.Id == NwsSource.Id
                && WeatherSources.Owner(WeatherDomain.Minutely, us, settings, "openmeteo")?.Info.Id == "openmeteo"
                && WeatherSources.Owner(WeatherDomain.Current, us, settings, "openmeteo")?.Info.Id == "openmeteo");
            check("Owners: with Open-Meteo, Tokyo has no warnings, London without a country code none either, and a place of unknown country within the United States' range asks NWS",
                WeatherSources.Owner(WeatherDomain.Warning, japan, settings, "openmeteo") is null
                && WeatherSources.Owner(WeatherDomain.Warning, london, settings, "openmeteo") is null
                && WeatherSources.Owner(WeatherDomain.Warning, unknown, settings, "openmeteo")?.Info.Id == NwsSource.Id
                && WeatherSources.Owner(WeatherDomain.Warning, china, settings, "openmeteo") is null);
            check("Owners: with QWeather, which has minutes only in China, a place abroad takes Open-Meteo's 15-minute precipitation",
                WeatherSources.Owner(WeatherDomain.Minutely, japan, settings, "hefeng")?.Info.Id == "openmeteo"
                && WeatherSources.Owner(WeatherDomain.Warning, us, settings, "hefeng")?.Info.Id == NwsSource.Id
                && WeatherSources.Owner(WeatherDomain.Minutely, china, settings, "hefeng")?.Info.Id != "openmeteo");
        }

        // 合成：完整刷新的快照，与后台读取的那份。
        static async Task Together(Action<string, bool> check)
        {
            WeatherCache.ReleaseMemory();
            var settings = new WeatherSettings();
            var city = new City("Seattle · Washington · United States", 47.62, -122.35) { CountryCode = "US", TimeZoneId = "America/Los_Angeles" };
            NwsSource.Get = (url, _) => Task.FromResult(new HttpResult(Fixture("nws-alerts-seattle.json"), 200));
            WeatherSources.All[0] = new CurrentOnly();
            var snapshot = await WeatherAggregator.FetchAsync(city, settings, "test-current", CancellationToken.None);
            check("A US place's snapshot holds the chosen source's weather and NWS's warnings, with NWS named for them",
                snapshot.Temperature == 7 && snapshot.Warnings.Length == 2 && snapshot.Sources.GetValueOrDefault("Warning") == "NWS"
                && snapshot.Sources.GetValueOrDefault("Current") == "Test");

            // 后台读取：分钟降水的时间戳按此刻生成（Open-Meteo 来源用真实时钟）。
            var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-8));
            var stamp = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute / 15 * 15, 0, now.Offset);
            string times = string.Join(",", Enumerable.Range(0, 10).Select(i => "\"" + stamp.AddMinutes(15 * i).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture) + "\""));
            string body = $$$"""{"utc_offset_seconds":-28800,"minutely_15":{"time":[{{{times}}}],"precipitation":[0,0,0.1,0.4,0.6,0.2,0,0,0,0]}}""";
            string probe = Fixture("openmeteo-minutely-seattle-probe.json");
            OpenMeteoMinutes.Get = (url, _) => Task.FromResult(new HttpResult(url.Contains("best_match", StringComparison.Ordinal) ? probe : body, 200));
            WeatherSources.All[0] = new OpenMeteoSource();
            var (part, sources) = await WeatherAggregator.FetchPartAsync(city, settings, "openmeteo", [WeatherDomain.Minutely, WeatherDomain.Warning], CancellationToken.None);
            check("Background read for a US place: eight 15-minute points from Open-Meteo and the warnings from NWS",
                part?.Minutes is { Count: 8 } minutes && minutes.All(point => point.SpanMinutes == 15) && part.Warnings is { Count: 2 }
                && sources.GetValueOrDefault("Minutely") == "Open-Meteo" && sources.GetValueOrDefault("Warning") == "NWS");
        }
    }
}
