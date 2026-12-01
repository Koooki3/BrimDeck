using System.Globalization;
using BrimDeck.Core;

// 小米天气来源、中国天气网格点实况与“自动”按地点选来源。
// 用 2026-12-01 录下的真实返回（Fixtures/xiaomi-*.json、weathercn-sk-dalang.json），不联网：请求由替身代答并计数，
// 时间用可注入的时钟推进，不实际等待。
static class WeatherXiaomiTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    // 代替 Open-Meteo：不联网，记下被调用的次数。
    private sealed class FakeOpenMeteo : IWeatherSource
    {
        public int Calls, HourCalls;
        public WeatherSourceInfo Info { get; } = new(WeatherRoute.OpenMeteo, "Open-Meteo", [WeatherDomain.Current, WeatherDomain.Hourly, WeatherDomain.Daily]);
        public bool CanServe(City city, WeatherSettings settings) => true;
        public Task<WeatherPart?> FetchAsync(City city, WeatherSettings settings, IReadOnlyCollection<WeatherDomain> need, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            if (need.Contains(WeatherDomain.Hourly)) Interlocked.Increment(ref HourCalls);
            return Task.FromResult<WeatherPart?>(new WeatherPart
            {
                Current = new CurrentPart { Temperature = 15, ObservedAt = DateTimeOffset.Now },
                Hours = need.Contains(WeatherDomain.Hourly) ? [new HourPoint { Time = "2000-01-01T00:00", Temperature = 1 }] : null
            });
        }
    }

    // 清掉内存与磁盘上的缓存，下一次取数重新请求（地点的来源记录不在这里）。
    private static void Clear()
    {
        WeatherCache.ReleaseMemory();
        try { if (Directory.Exists(WeatherFiles.CacheRoot)) Directory.Delete(WeatherFiles.CacheRoot, true); }
        catch (IOException) { }
    }

    public static async Task Run(Action<string, bool> check)
    {
        string originalRoot = WeatherFiles.Root;
        string root = Path.Combine(Path.GetTempPath(), "brimdeck-weather-xiaomi-" + Guid.NewGuid().ToString("N"));
        WeatherFiles.UseRoot(root);
        string language = Loc.Language;
        var xiaomiGet = XiaomiSource.Get;
        var gridGet = WeatherCnGrid.Get;
        var routeGet = WeatherRoute.Get;
        var routeClock = WeatherRoute.Clock;
        var nwsGet = NwsSource.Get;
        var previousSource = WeatherSources.All[0];
        var cacheClock = WeatherCache.Clock;
        var minutesGet = OpenMeteoMinutes.Get;
        try
        {
            Loc.Use(Loc.Chinese);
            NwsSource.Get = (_, _) => Task.FromResult(new HttpResult(null, 400));
            Parsing(check);
            await Routes(check);
            await Together(check);
            await Ahead(check);
            await Precision(check);
        }
        finally
        {
            Loc.Use(language);
            XiaomiSource.Get = xiaomiGet;
            WeatherCnGrid.Get = gridGet;
            WeatherRoute.Get = routeGet;
            WeatherRoute.Clock = routeClock;
            NwsSource.Get = nwsGet;
            WeatherSources.All[0] = previousSource;
            WeatherCache.Clock = cacheClock;
            OpenMeteoMinutes.Get = minutesGet;
            WeatherRoute.Forget();
            Clear();
            WeatherFiles.UseRoot(originalRoot);
            try { if (Directory.Exists(root)) Directory.Delete(root, true); }
            catch { }
        }
    }

    // 解析与换算，全部对照录下的返回逐项核对。
    private static void Parsing(Action<string, bool> check)
    {
        string all = Fixture("xiaomi-all-dalang.json"), hourly = Fixture("xiaomi-hourly-dalang.json");
        var at = DateTimeOffset.Parse("2026-12-01T00:29:57+08:00", CultureInfo.InvariantCulture);
        var grid = WeatherCnGrid.Parse(Fixture("weathercn-sk-dalang.json"), at)!;
        check("China Weather grid: 21.1°, 82 %, north wind of force 0, clear (n00) at night",
            grid.Temperature == 21.1 && grid.Humidity == 82 && grid.WindScale == 0 && grid.WindDir == "北风" && grid.WindDirDeg == 0
            && grid.Code == 0 && grid.IsDay == false && grid.ObservedAt == at);
        check("China Weather grid: an answer without a temperature is not a reading", WeatherCnGrid.Parse("""{"WS":"","temp":""}""", at) is null);

        var part = XiaomiSource.Parse(all, hourly, grid, chinese: true)!;
        var now = part.Current!;
        check("Xiaomi current with the grid: temperature, humidity, wind and weather from the grid; pressure and UV from Xiaomi; feels-like moved by the grid's difference (20 + 21.1 − 19)",
            now.Temperature == 21.1 && now.Humidity == 82 && now.WindScale == 0 && now.WindDir == "北风" && now.Code == 0 && now.IsDay == false
            && Math.Abs(now.FeelsLike!.Value - 22.1) < 1e-9 && now.PressureHpa == 1016 && now.Uv == 0 && now.VisibilityKm is null);
        check("Xiaomi current with the grid: the current conditions are credited to China Weather and Xiaomi Weather",
            part.Credits?.GetValueOrDefault(WeatherDomain.Current) == "中国天气网 + 小米天气");

        var alone = XiaomiSource.Parse(all, hourly, null, chinese: true)!;
        check("Xiaomi current without the grid: Xiaomi's own 19°, 79 %, 5 km/h from 129°, published 00:24:10, credited to Xiaomi alone",
            alone.Current!.Temperature == 19 && alone.Current.Humidity == 79 && alone.Current.WindKmh == 5 && alone.Current.WindDirDeg == 129
            && alone.Current.ObservedAt == DateTimeOffset.Parse("2026-12-01T00:24:10+08:00", CultureInfo.InvariantCulture) && alone.Credits is null);

        var days = part.Days!;
        var today = days.First(day => day.Date == "2026-12-01");
        check("Xiaomi days: yesterday and 14 days from today; today 26°/18°, clear by day and partly cloudy (1) at night, sun 06:49–17:39",
            days.Count == 15 && days[0].Date == "2026-11-30" && days[1].Date == "2026-12-01" && days[^1].Date == "2026-12-14"
            && today.HighC == 26 && today.LowC == 18 && today.Code == 0 && today.NightCode == 2
            && today.Sunrise == "2026-12-01T06:49" && today.Sunset == "2026-12-01T17:39");
        check("Xiaomi days: chance of precipitation, AQI and wind by day and by night (km/h and degrees)",
            today.RainProb == 0 && today.Aqi == 78 && today.WindMaxKmh == 5 && today.WindDirDeg == 129
            && days[2].WindMaxKmh == 4.89 && days[2].NightWindMaxKmh == 6.57 && days[2].WindDirDeg == 90.99 && days[2].NightWindDirDeg == 132.34);
        check("Xiaomi yesterday: 25°/18°, clear then partly cloudy",
            days[0].HighC == 25 && days[0].LowC == 18 && days[0].Code == 0 && days[0].NightCode == 2 && days[0].Sunrise == "2026-11-30T06:48");

        var hours = part.Hours!;
        check("Xiaomi hours: 23 from the next hour (01:00), with temperature, weather, chance of precipitation, AQI and wind",
            hours.Count == 23 && hours[0].Time == "2026-12-01T01:00" && hours[^1].Time == "2026-12-01T23:00"
            && hours[0].Temperature == 20 && hours[0].Code == 0 && hours[0].RainProb == 0 && hours[0].Aqi == 83
            && hours[0].WindKmh == 5.73 && hours[0].WindDirDeg == 120.59 && hours[^1].Code == 2);
        check("Xiaomi summary: the hourly answer's sentence in Chinese, none in English",
            part.Summary == "晴，云渐多，今天早晨6点钟后转至多云" && XiaomiSource.Parse(all, hourly, grid, chinese: false)!.Summary is null);

        var air = part.Air!;
        check("Xiaomi air: China's AQI 78 (band 2), six pollutants with CO in mg/m³, the advice, no primary pollutant",
            air.Aqi == 78 && air.Level == 2 && air.Standard == "cn-mee" && air.Pm25 == 46 && air.Pm10 == 88
            && air.Pollutants["pm2p5"] == 46 && air.Pollutants["co"] == 0.8 && air.Pollutants["o3"] == 64 && air.Pollutants["no2"] == 45 && air.Pollutants["so2"] == 6
            && air.Primary is null && air.HealthGeneral == "空气质量可以接受，可能对少数异常敏感的人群健康有较弱影响");

        var minutes = part.Minutes!;
        check("Xiaomi minutes: 120 one-minute values as 24 five-minute points from the publishing minute, all dry",
            minutes.Count == 24 && minutes[0].Time == "2026-12-01T00:29+08:00" && minutes[1].Time == "2026-12-01T00:34+08:00"
            && minutes.All(point => point.SpanMinutes == 5 && point.Precip == 0));
        check("Xiaomi minutes: the description without its closing tilde in Chinese, none in English",
            part.MinuteSummary == "未来两小时不会下雨，您可以放心出门" && XiaomiSource.Parse(all, hourly, grid, chinese: false)!.MinuteSummary is null);
        check("Xiaomi warnings: an empty list is an answer (no warning now)", part.Warnings is { Count: 0 });

        var fog = XiaomiSource.Parse(Fixture("xiaomi-all-zhongjiang.json"), null, null, chinese: true)!;
        var warning = fog.Warnings!.Single();
        check("Xiaomi warning (Zhongjiang): orange fog, its text, the advice in one sentence, the time, no issuer",
            warning.Level == "orange" && warning.Type == "大雾" && warning.Title == "中江大雾橙色预警" && warning.Text.StartsWith("中江县气象台", StringComparison.Ordinal)
            && warning.Instruction == "注意防护，佩戴防护口罩；小心驾驶，减速慢行。" && warning.Sender == ""
            && warning.IssuedAt == DateTimeOffset.Parse("2026-12-01T00:05:00+08:00", CultureInfo.InvariantCulture)
            && WeatherText.WarningName(warning) == "大雾橙色预警" && WeatherText.Tone(warning) == WarningTone.Orange);
        check("Xiaomi current (Zhongjiang): fog (18) is WMO 45", fog.Current!.Code == 45);
        // 中江：小米的实况 7°、体感 12°。格点温度为 5.4° 时，体感随之平移到 10.4°，保持小米给出的 5° 差距。
        string zhongjiang = Fixture("xiaomi-all-zhongjiang.json");
        var cold = new CurrentPart { Temperature = 5.4, ObservedAt = at };
        var shifted = XiaomiSource.Parse(zhongjiang, null, cold, chinese: true)!.Current!;
        check("Xiaomi feels-like with the grid (Zhongjiang): 12 + (5.4 − 7) = 10.4, beside the grid's 5.4",
            shifted.Temperature == 5.4 && Math.Abs(shifted.FeelsLike!.Value - 10.4) < 1e-9);
        check("Xiaomi feels-like without the grid (Zhongjiang): Xiaomi's own 12 beside its own 7",
            fog.Current.Temperature == 7 && fog.Current.FeelsLike == 12);
        var noFeels = XiaomiSource.Parse(zhongjiang.Replace("\"current\":{\"feelsLike\":{\"unit\":\"℃\",\"value\":\"12\"},", "\"current\":{", StringComparison.Ordinal), null, cold, chinese: true)!.Current!;
        check("Xiaomi feels-like with the grid but without Xiaomi's feels-like: none, not estimated", noFeels.Temperature == 5.4 && noFeels.FeelsLike is null);

        check("Weather codes: China Weather's codes, with or without the day or night letter; unknown codes are left out",
            XiaomiSource.CodeOf("0") == 0 && XiaomiSource.CodeOf("n00") == 0 && XiaomiSource.CodeOf("d01") == 2 && XiaomiSource.CodeOf("7") == 61
            && XiaomiSource.CodeOf("19") == 66 && XiaomiSource.CodeOf("53") == 5 && XiaomiSource.CodeOf("14") == 71 && XiaomiSource.CodeOf("99") is null
            && XiaomiSource.CodeOf("") is null);
        check("Xiaomi answers: an error body is not taken, the recorded bodies are",
            !XiaomiSource.Usable("all", """{"status":-1}""") && !XiaomiSource.Usable("all", "<html>") && XiaomiSource.Usable("all", all) && XiaomiSource.Usable("hourly", hourly));
    }

    // 按地点决定来源：编号、按坐标查询并记住、失败后隔一段时间再查、暂停小米。
    private static async Task Routes(Action<string, bool> check)
    {
        var clock = DateTimeOffset.Parse("2026-12-01T09:00:00+08:00", CultureInfo.InvariantCulture);
        WeatherRoute.Clock = () => clock;
        int lookups = 0;
        string? answer = Fixture("xiaomi-geo-dalang.json");
        int status = 200;
        WeatherRoute.Get = (_, _) => { lookups++; return Task.FromResult(new HttpResult(answer, status)); };
        var token = CancellationToken.None;

        var saved = new City("大朗镇 · 东莞市 · 广东省 · 中国", 22.94, 113.94, "101281601") { CountryCode = "CN" };
        check("Route: a place with its China Weather number uses Xiaomi without asking",
            await WeatherRoute.SourceAsync(saved, WeatherSettings.AutoSource, token) == XiaomiSource.Id && lookups == 0);
        check("Route: a chosen source is used as chosen", await WeatherRoute.SourceAsync(saved, "openmeteo", token) == "openmeteo"
            && await WeatherRoute.SourceAsync(saved, HeFengSource.Id, token) == HeFengSource.Id);

        var located = new City("当前位置", 22.94, 113.94);
        check("Route: a place without a number is looked up once by its position (weathercn: → Xiaomi)",
            await WeatherRoute.SourceAsync(located, WeatherSettings.AutoSource, token) == XiaomiSource.Id && lookups == 1
            && await WeatherRoute.KeyAsync(located, token) == "weathercn:101281601" && lookups == 1);
        WeatherRoute.Forget();
        check("Route: the answer is kept across a restart", await WeatherRoute.SourceAsync(located, WeatherSettings.AutoSource, token) == XiaomiSource.Id && lookups == 1);

        answer = Fixture("xiaomi-geo-seattle.json");
        var seattle = new City("Seattle", 47.6062, -122.3321);
        check("Route: a place Xiaomi answers with accu: uses Open-Meteo, and is not asked again",
            await WeatherRoute.SourceAsync(seattle, WeatherSettings.AutoSource, token) == "openmeteo" && lookups == 2
            && await WeatherRoute.SourceAsync(seattle, WeatherSettings.AutoSource, token) == "openmeteo" && lookups == 2);
        var tokyo = new City("东京 · 东京都 · 日本", 35.68, 139.69) { CountryCode = "JP" };
        check("Route: a place with a country code outside China uses Open-Meteo without asking",
            await WeatherRoute.SourceAsync(tokyo, WeatherSettings.AutoSource, token) == "openmeteo" && lookups == 2);

        answer = null; status = -1;
        var away = new City("当前位置", 30.27, 120.15);
        check("Route: a failed lookup falls back to Open-Meteo",
            await WeatherRoute.SourceAsync(away, WeatherSettings.AutoSource, token) == "openmeteo" && lookups == 3);
        clock = clock.AddMinutes(20);
        check("Route: within 30 minutes of a failed lookup it is not asked again",
            await WeatherRoute.SourceAsync(away, WeatherSettings.AutoSource, token) == "openmeteo" && lookups == 3);
        answer = Fixture("xiaomi-geo-dalang.json"); status = 200;
        clock = clock.AddMinutes(11);
        check("Route: after 30 minutes it is asked again",
            await WeatherRoute.SourceAsync(away, WeatherSettings.AutoSource, token) == XiaomiSource.Id && lookups == 4);
        answer = "[]";
        var nowhere = new City("当前位置", 10.0, 10.0);
        await WeatherRoute.SourceAsync(nowhere, WeatherSettings.AutoSource, token);
        clock = clock.AddHours(2);
        await WeatherRoute.SourceAsync(nowhere, WeatherSettings.AutoSource, token);
        check("Route: a position Xiaomi finds nothing for uses Open-Meteo and is asked again only the next day", lookups == 5);

        WeatherRoute.Pause(saved);
        check("Route: a place whose Xiaomi failed uses Open-Meteo for 30 minutes",
            await WeatherRoute.SourceAsync(saved, WeatherSettings.AutoSource, token) == "openmeteo");
        clock = clock.AddMinutes(31);
        check("Route: then Xiaomi again", await WeatherRoute.SourceAsync(saved, WeatherSettings.AutoSource, token) == XiaomiSource.Id);
    }

    // 合成：完整刷新与后台读取，以及小米失败时改用 Open-Meteo。
    private static async Task Together(Action<string, bool> check)
    {
        Clear();
        var settings = new WeatherSettings();
        var city = new City("大朗镇 · 东莞市 · 广东省 · 中国", 22.94, 113.94, "101281601") { CountryCode = "CN" };
        var fake = new FakeOpenMeteo();
        WeatherSources.All[0] = fake;
        int alls = 0, hourlies = 0, grids = 0;
        bool broken = false;
        XiaomiSource.Get = (url, _) =>
        {
            if (broken) return Task.FromResult(new HttpResult(null, -1));
            if (url.Contains("/weather/all?", StringComparison.Ordinal)) { Interlocked.Increment(ref alls); return Task.FromResult(new HttpResult(Fixture("xiaomi-all-dalang.json"), 200)); }
            Interlocked.Increment(ref hourlies);
            return Task.FromResult(new HttpResult(Fixture("xiaomi-hourly-dalang.json"), 200));
        };
        WeatherCnGrid.Get = (_, _) => { Interlocked.Increment(ref grids); return Task.FromResult(new HttpResult(Fixture("weathercn-sk-dalang.json"), 200)); };

        var snapshot = await WeatherAggregator.FetchAsync(city, settings, WeatherSettings.AutoSource, CancellationToken.None);
        check("Automatic, a place in China: the snapshot is Xiaomi's, its current conditions China Weather's grid, kept under \"auto\"",
            snapshot.Temperature == 21.1 && snapshot.Sources.GetValueOrDefault("Daily") == "小米天气"
            && snapshot.Sources.GetValueOrDefault("Current") == "中国天气网 + 小米天气" && snapshot.Sources.GetValueOrDefault("Warning") == "小米天气"
            && snapshot.Sources.GetValueOrDefault("Air") == "小米天气" && snapshot.Air?.Aqi == 78 && snapshot.CityKey.EndsWith("|auto", StringComparison.Ordinal));
        check("Automatic, a place in China: one request for the whole, one for the hours, one for the grid (yesterday and warnings not asked again)",
            alls == 1 && hourlies == 1 && grids == 1);
        check("Automatic, a place in China: the hourly summary is kept", snapshot.Summary == "晴，云渐多，今天早晨6点钟后转至多云");

        Clear();
        var (part, sources) = await WeatherAggregator.FetchPartAsync(city, settings, WeatherSettings.AutoSource,
            [WeatherDomain.Current, WeatherDomain.Warning, WeatherDomain.Minutely], CancellationToken.None);
        check("Background read, a place in China: current, warnings and minutes from one Xiaomi request and the grid",
            part?.Current?.Temperature == 21.1 && part.Warnings is { Count: 0 } && part.Minutes is { Count: 24 }
            && sources.GetValueOrDefault("Current") == "中国天气网 + 小米天气" && sources.GetValueOrDefault("Warning") == "小米天气"
            && sources.GetValueOrDefault("Minutely") == "小米天气" && alls == 2 && grids == 2);

        Clear();
        WeatherCnGrid.Get = (_, _) => Task.FromResult(new HttpResult(null, 500));
        var noGrid = await WeatherAggregator.FetchAsync(city, settings, WeatherSettings.AutoSource, CancellationToken.None);
        check("Without the grid the current conditions are Xiaomi's own, credited to Xiaomi Weather",
            noGrid.Temperature == 19 && noGrid.Sources.GetValueOrDefault("Current") == "小米天气");

        Clear();
        broken = true;
        int before = fake.Calls;
        var fallback = await WeatherAggregator.FetchAsync(city, settings, WeatherSettings.AutoSource, CancellationToken.None);
        check("Xiaomi failing: the place falls back to Open-Meteo, named so, still kept under \"auto\"",
            fallback.Temperature == 15 && fallback.Sources.GetValueOrDefault("Current") == "Open-Meteo" && !fallback.Sources.ContainsKey("Warning")
            && WeatherRoute.Paused(city) && fake.Calls > before && fallback.CityKey.EndsWith("|auto", StringComparison.Ordinal));
        int tried = alls;
        broken = false;
        var paused = await WeatherAggregator.FetchAsync(city, settings, WeatherSettings.AutoSource, CancellationToken.None);
        check("Xiaomi paused: the next refresh goes to Open-Meteo without asking Xiaomi", paused.Sources.GetValueOrDefault("Current") == "Open-Meteo" && alls == tried);

        var elsewhere = new City("大朗镇 · 东莞市 · 广东省 · 中国", 22.95, 113.95, "101281601") { CountryCode = "CN" };
        broken = true;
        Clear();
        var (backgroundPart, backgroundSources) = await WeatherAggregator.FetchPartAsync(elsewhere, settings, WeatherSettings.AutoSource, [WeatherDomain.Current], CancellationToken.None);
        check("Background read with Xiaomi failing: Open-Meteo's current conditions, named so",
            backgroundPart?.Current?.Temperature == 15 && backgroundSources.GetValueOrDefault("Current") == "Open-Meteo" && WeatherRoute.Paused(elsewhere));

        var chosen = await WeatherAggregator.FetchAsync(new City("Seattle", 47.61, -122.33) { CountryCode = "US" }, settings, "openmeteo", CancellationToken.None);
        check("A chosen source is not turned into another one", chosen.Sources.GetValueOrDefault("Current") == "Open-Meteo" && chosen.CityKey.EndsWith("|openmeteo", StringComparison.Ordinal));

        // 小米的 weather/all 取到、逐小时接口失败：逐小时改由 Open-Meteo 提供，其余仍是小米的。
        Clear();
        broken = false;
        WeatherCnGrid.Get = (_, _) => Task.FromResult(new HttpResult(Fixture("weathercn-sk-dalang.json"), 200));
        var hourlyBroken = XiaomiSource.Get;
        XiaomiSource.Get = (url, token) => url.Contains("/weather/forecast/hourly?", StringComparison.Ordinal) ? Task.FromResult(new HttpResult(null, 500)) : hourlyBroken(url, token);
        var mixed = new City("大朗镇 · 东莞市 · 广东省 · 中国", 22.97, 113.97, "101281601") { CountryCode = "CN" };
        int hourCalls = fake.HourCalls;
        var noHours = await WeatherAggregator.FetchAsync(mixed, settings, WeatherSettings.AutoSource, CancellationToken.None);
        check("Xiaomi's hours failing alone: the hours come from Open-Meteo, named so, the rest stays Xiaomi's and Xiaomi is not paused",
            noHours.Sources.GetValueOrDefault("Hourly")?.StartsWith("Open-Meteo", StringComparison.Ordinal) == true && fake.HourCalls > hourCalls
            && noHours.Sources.GetValueOrDefault("Daily") == "小米天气" && noHours.Temperature == 21.1 && !WeatherRoute.Paused(mixed));
        XiaomiSource.Get = hourlyBroken;
    }

    // 后台读取把即将到期的缓存当作已到期：间隔与有效期都是 15 分钟时，下一次读取要重新请求，而不是再用一次旧的。
    private static async Task Ahead(Action<string, bool> check)
    {
        Clear();
        var clock = DateTimeOffset.Parse("2026-12-01T09:00:00+08:00", CultureInfo.InvariantCulture);
        WeatherCache.Clock = () => clock;
        int fetches = 0;
        Task<string?> Fetch(CancellationToken _) { fetches++; return Task.FromResult<string?>("body " + fetches); }
        var life = TimeSpan.FromMinutes(15);
        await WeatherCache.GetAsync<string>("test", "ahead", life, Fetch, CancellationToken.None);
        // 第一次读取 09:00 开始、09:00:30 取到；下一次读取 09:15 开始，条目才 14 分 30 秒。
        clock = clock.AddSeconds(30);
        Clear();
        fetches = 0;
        await WeatherCache.GetAsync<string>("test", "ahead", life, Fetch, CancellationToken.None);
        clock = clock.AddMinutes(14).AddSeconds(30);
        var plain = await WeatherCache.GetAsync<string>("test", "ahead", life, Fetch, CancellationToken.None);
        check("Cache: an entry 14½ minutes old in a 15-minute life is still taken when nothing asks for a margin", fetches == 1 && plain == "body 1");
        using (WeatherCache.Ahead(WeatherPlan.Ahead))
        {
            var renewed = await WeatherCache.GetAsync<string>("test", "ahead", life, Fetch, CancellationToken.None);
            check("Cache: the background reading's margin takes it as expired and asks again", fetches == 2 && renewed == "body 2");
            clock = clock.AddMinutes(5);
            var kept = await WeatherCache.GetAsync<string>("test", "ahead", life, Fetch, CancellationToken.None);
            check("Cache: with the margin, an entry well within its life is still taken", fetches == 2 && kept == "body 2");
        }
        check("Plan: the margin is longer than a request may take (40 s) and shorter than the shortest interval",
            WeatherPlan.Ahead > TimeSpan.FromSeconds(40) && WeatherPlan.Ahead < WeatherPlan.Interval(MemoryMode.Smooth, HeFengSource.Id));
        WeatherCache.Clock = () => DateTimeOffset.Now;
    }

    // Open-Meteo 的请求只带 4 位小数的坐标。
    private static async Task Precision(Action<string, bool> check)
    {
        Clear();
        string? asked = null;
        OpenMeteoMinutes.Get = (url, _) => { asked = url; return Task.FromResult(new HttpResult(null, 400)); };
        await OpenMeteoMinutes.FetchAsync(new City("当前位置", 47.606209123, -122.332071456), () => DateTimeOffset.Now, CancellationToken.None);
        check("Open-Meteo: the position is sent with 4 decimals", asked?.Contains("latitude=47.6062&longitude=-122.3321&", StringComparison.Ordinal) == true);
    }
}
