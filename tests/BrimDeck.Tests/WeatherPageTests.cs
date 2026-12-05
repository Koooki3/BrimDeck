using System.Globalization;
using BrimDeck.Core;

// The weather page's rules: the one-sentence summary, the next two hours' precipitation, how readings are written, the warnings'
// names and tones, and the conversion of the first weather page's settings.
static class WeatherPageTests
{
    public static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            Summary(check);
            Rain(check);
            Text(check);
            Loc.Use(Loc.English);
            English(check);
        }
        finally { Loc.Use(language); }
        Settings(check);
        Alerted(check);
    }

    // A snapshot of a city at UTC+8 at 14:20 on 2026-11-25, with 24 hours from 14:00.
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 14, 20, 0, TimeSpan.FromHours(8));

    private static WeatherSnapshot Snapshot(Func<int, HourPoint>? hour = null, int? code = 2, double? yesterdayHigh = 18, double todayHigh = 15)
    {
        var start = new DateTime(2026, 11, 25, 14, 0, 0);
        return new WeatherSnapshot
        {
            Name = "五常街道 · 余杭区 · 杭州市", Today = "2026-11-25", TimeZoneId = "", UtcOffsetMinutes = 480, FetchedAt = Now,
            Current = new CurrentPart { Temperature = 13, FeelsLike = 12, Code = code, IsDay = true },
            Hours = Enumerable.Range(0, 24).Select(i =>
            {
                var point = hour?.Invoke(i) ?? new HourPoint { Code = 2, Temperature = 13 - Math.Min(i, 12) * .5, RainProb = 0 };
                point.Time = start.AddHours(i).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
                return point;
            }).ToArray(),
            Days =
            [
                new DayPoint { Date = "2026-11-24", HighC = yesterdayHigh, LowC = 9 },
                new DayPoint { Date = "2026-11-25", HighC = todayHigh, LowC = 7, Code = 2 },
                new DayPoint { Date = "2026-11-26", HighC = 12, LowC = 8, Code = 61 }
            ]
        };
    }

    private static MinutePoint[] Minutes(Func<int, double> precip, int span = 5)
        => Enumerable.Range(0, 120 / span).Select(i => new MinutePoint
        {
            Time = Now.AddMinutes(-Now.Minute % span + i * span).ToString("yyyy-MM-ddTHH:mmzzz", CultureInfo.InvariantCulture),
            Precip = precip(i), SpanMinutes = span
        }).ToArray();

    private static void Summary(Action<string, bool> check)
    {
        var plain = Snapshot();
        string sentence = WeatherSummary.Sentence(plain, Now, TemperatureUnit.Celsius);
        check("Weather summary: no precipitation, the night's low and a cooler day than yesterday",
            sentence == "24 小时内无降水。夜间降到 7°C，比昨天低 3°C。");
        var clearing = Snapshot(i => new HourPoint { Code = i >= 3 ? 0 : 2, Temperature = 13, RainProb = 0 }, yesterdayHigh: 15);
        check("Weather summary: the sky turning clear is said with its time of day",
            WeatherSummary.Sentence(clearing, Now, TemperatureUnit.Celsius).StartsWith("今天多云，傍晚起转晴。", StringComparison.Ordinal));
        var showers = Snapshot(i => new HourPoint { Code = i == 4 ? 61 : 2, Temperature = 12, RainProb = i == 4 ? 70 : 10 }, yesterdayHigh: 15);
        check("Weather summary: rain later today is said from its hour",
            WeatherSummary.Sentence(showers, Now, TemperatureUnit.Celsius).StartsWith("傍晚起有雨。", StringComparison.Ordinal));
        var small = Snapshot(yesterdayHigh: 17);
        check("Weather summary: a difference under 3 degrees from yesterday is not said",
            !WeatherSummary.Sentence(small, Now, TemperatureUnit.Celsius).Contains("昨天", StringComparison.Ordinal));
        var fahrenheit = WeatherSummary.Sentence(plain, Now, TemperatureUnit.Fahrenheit);
        check("Weather summary: Fahrenheit converts the low and the difference", fahrenheit.Contains("45°F", StringComparison.Ordinal) && fahrenheit.Contains("低 5°F", StringComparison.Ordinal));
        var own = Snapshot();
        own.Summary = "今天多云，最高 15 度";
        check("Weather summary: the source's own sentence stands for the rules, the difference from yesterday after it",
            WeatherSummary.Sentence(own, Now, TemperatureUnit.Celsius) == "今天多云，最高 15 度。比昨天低 3°C。");
        own.Minutes = Minutes(i => i >= 5 && i < 17 ? .2 : 0);
        check("Weather summary: rain within two hours still comes before the source's sentence",
            WeatherSummary.Sentence(own, Now, TemperatureUnit.Celsius) is var rainy && rainy.Contains("分钟后开始下雨", StringComparison.Ordinal) && rainy.Contains("夜间降到", StringComparison.Ordinal) && !rainy.Contains("最高 15 度", StringComparison.Ordinal));
    }

    private static void Rain(Action<string, bool> check)
    {
        var rain = Snapshot();
        rain.Minutes = Minutes(i => i >= 5 && i < 17 ? .2 : 0);
        var outlook = WeatherSummary.Outlook(rain, Now);
        check("Rain outlook: 24 five-minute bars, starting and stopping", outlook is { Bars.Length: 24, StartsIn: > 0, StopsIn: > 0, Raining: false });
        check("Rain alert words", outlook is { } o && WeatherSummary.RainAlert(o) == $"{o.StartsIn} 分钟后有雨");
        check("Weather summary: rain within two hours is said from the minutes",
            WeatherSummary.Sentence(rain, Now, TemperatureUnit.Celsius).Contains("分钟后开始下雨", StringComparison.Ordinal));
        rain.MinuteSummary = "未来两小时有小雨";
        check("Weather summary: QWeather's own words for its minutes are used as they are",
            WeatherSummary.Sentence(rain, Now, TemperatureUnit.Celsius).StartsWith("未来两小时有小雨。", StringComparison.Ordinal));
        var quarters = Snapshot();
        quarters.Minutes = Minutes(i => i >= 2 ? .5 : 0, 15);
        var fifteen = WeatherSummary.Outlook(quarters, Now);
        check("Rain outlook: Open-Meteo's fifteen-minute values make 8 bars, and the alert counts whole spans",
            fifteen is { Bars.Length: 8, StartsIn: 30, BarMinutes: 15 } && WeatherSummary.RainAlert(fifteen) == "30 分钟后有雨");
        check("Rain outlook: a bar holds the millimetres of its own span", fifteen is { } f && Math.Abs(f.Bars[2] - .5) < 1e-9 && f.Bars[0] == 0);
        // T/CMSA 0013—2019's 10-minute grades halved for five-minute bars; the AMS rates a quarter for fifteen-minute bars.
        var china = RainLevels.For(true, 5);
        check("Rain grades in China: five-minute bars start each grade at half the 10-minute figure",
            new[] { .1, .25, .5, 1, 2.5, 7.5, 7.6 }.Select(amount => RainLevels.Of(china, amount)).SequenceEqual([0, 1, 2, 3, 4, 4, 5]));
        var abroad = RainLevels.For(false, 15);
        check("Rain grades elsewhere: fifteen-minute bars, a grade above a quarter of the hourly rate",
            new[] { .1, .625, .63, 1.9, 1.91 }.Select(amount => RainLevels.Of(abroad, amount)).SequenceEqual([0, 0, 1, 1, 2]));
        var dry = Snapshot();
        dry.Minutes = Minutes(_ => 0, 15);
        check("Rain outlook: dry minutes give no precipitation", WeatherSummary.Outlook(dry, Now) is { Any: false });
        check("Rain outlook: no minutes give no outlook", WeatherSummary.Outlook(Snapshot(), Now) is null);
        var now = Snapshot();
        now.Minutes = Minutes(i => i < 3 ? 1 : 0);
        check("Rain outlook: rain under way stops within the window", WeatherSummary.Outlook(now, Now) is { Raining: true, StopsIn: 15 });
    }

    private static void Text(Action<string, bool> check)
    {
        check("Degrees round half away from zero, never show -0 and carry their unit", WeatherText.Degree(-0.4, TemperatureUnit.Celsius) == "0°C" && WeatherText.Degree(-17.5, TemperatureUnit.Celsius) == "-18°C");
        check("Fahrenheit", WeatherText.Degree(13, TemperatureUnit.Fahrenheit) == "55°F" && WeatherText.Figure(13, TemperatureUnit.Fahrenheit) == "55");
        check("A day's range has one unit", WeatherText.Range(7, 15, TemperatureUnit.Celsius) == "7～15°C" && WeatherText.Range(-12.4, -3, TemperatureUnit.Celsius) == "-12～-3°C"
            && WeatherText.Range(null, 15, TemperatureUnit.Celsius) == "15°C" && WeatherText.Range(null, null, TemperatureUnit.Celsius) is null);
        check("Wind on the Beaufort scale", WeatherText.Wind(15, null, 45, null, WindUnit.Scale) == "东北 3 级" && WeatherText.Wind(15, null, 45, 4, WindUnit.Scale, wind: true) == "东北风 4 级");
        check("Wind in a speed", WeatherText.Wind(19.3, "W", null, null, WindUnit.Mph) == "西 12 mph");
        check("Pressure and distance follow the temperature unit", WeatherText.Pressure(1019, TemperatureUnit.Fahrenheit) == "30.09 inHg" && WeatherText.Pressure(1021, TemperatureUnit.Celsius) == "1021 hPa"
            && WeatherText.Distance(16.1, TemperatureUnit.Fahrenheit) == "10 mi");
        check("UV levels", WeatherText.Uv(2) == "2 弱" && WeatherText.Uv(7.4) == "7 强");
        check("Air quality levels", WeatherText.AirLevel(45) == "优" && WeatherText.AirLevel(500) == "严重");
        check("A day turning to rain", WeatherText.DayCondition(new DayPoint { Code = 2, NightCode = 61 }) == "多云转小雨");
        var yellow = new WarningItem { Type = "大风", Level = "yellow", Title = "杭州市气象台发布大风黄色预警" };
        check("Warning names and tones", WeatherText.WarningName(yellow) == "大风黄色预警" && WeatherText.Tone(yellow) == WarningTone.Yellow
            && WeatherText.Tone(new WarningItem { Level = "severe" }) == WarningTone.Orange && WeatherText.Tone(new WarningItem { Level = "red" }) == WarningTone.Red);
        var past = new WarningItem { Type = "暴雪", Level = "red", ExpireTime = Now.AddHours(-1) };
        check("Expired warnings are left out, the most severe comes first",
            WeatherText.Active([yellow, past, new WarningItem { Type = "寒潮", Level = "orange" }], Now).Select(w => w.Type).SequenceEqual(["寒潮", "大风"]));
        check("Moon phase on a full moon", WeatherText.MoonPhase(new DateOnly(2026, 11, 24)) is "满月" or "盈凸月");
        var coastal = new WarningItem { Type = "Coastal Flood Warning", Level = "moderate" };
        check("Warnings in English: the event is its own name, its severity its tone, the others counted after it",
            WeatherText.WarningName(coastal) == "Coastal Flood Warning" && WeatherText.Tone(coastal) == WarningTone.Yellow
            && WeatherText.Tone(new WarningItem { Level = "minor" }) == WarningTone.Blue && WeatherText.Tone(new WarningItem { Level = "extreme" }) == WarningTone.Red
            && WeatherText.WarningCount(2) == " 等 2 条" && WeatherText.WarningCount(1) == "");
        check("Warning text: lines broken at a width are joined, an empty line starts a paragraph",
            WeatherText.Paragraphs("* WHAT...Coastal flooding\nexpected.\n\n* WHERE...Seattle.\r\n").SequenceEqual(["* WHAT...Coastal flooding expected.", "* WHERE...Seattle."]));
        check("NWS warnings keep the event's own words in the Chinese interface too, with no color added",
            WeatherText.WarningName(new WarningItem { Id = "urn:oid:2.49.0.1.840.0.abc.001.1", Type = "Small Craft Hazard", Level = "minor" }) == "Small Craft Hazard");
        var sources = new Dictionary<string, string> { ["Current"] = "中国天气网 + 小米天气", ["Hourly"] = "小米天气", ["Daily"] = "小米天气", ["Warning"] = "小米天气", ["Air"] = "小米天气" };
        check("Footer tooltip: each source text once with its parts, in the page's order",
            WeatherText.SourceList(sources) == "实况：中国天气网 + 小米天气\n逐小时、逐日、空气质量、预警：小米天气");
        check("Footer tooltip: none where one service gives everything",
            WeatherText.SourceList(new Dictionary<string, string> { ["Current"] = "Open-Meteo", ["Daily"] = "Open-Meteo" }) is null && WeatherText.SourceList(new Dictionary<string, string>()) is null);
        check("Snow and haze codes", WeatherCodes.FromHeFeng("502") == 5 && WeatherCodes.FromHeFeng("507") == 7 && WeatherText.Condition(5) == "霾");
        check("Freezing rain text is not ordinary rain", WeatherCodes.FromText("冻雨") == 66 && WeatherCodes.FromText("小雨") == 61);
    }

    // The record of alerted warnings, with the time given rather than read from the clock.
    private static void Alerted(Action<string, bool> check)
    {
        static WarningItem Nws(string id, DateTimeOffset? expires = null) => new() { Id = "urn:oid:2.49.0.1.840.0." + id, Type = "Wind Advisory", Sender = "NWS Seattle WA", Level = "minor", ExpireTime = expires };
        string first = WeatherAlerted.Key("id:1", Nws("a.001")), update = WeatherAlerted.Key("id:1", Nws("b.002"));
        check("Warning key: an NWS update under a new number is the same warning; another office's is not",
            first == update && first == "id:1|nws|Wind Advisory|NWS Seattle WA" && first != WeatherAlerted.Key("id:1", new WarningItem { Id = "urn:oid:2.49.0.1.840.0.c", Type = "Wind Advisory", Sender = "NWS Portland OR" }));
        check("Warning key: other sources by their number, else by kind, level and issue time",
            WeatherAlerted.Key("id:1", new WarningItem { Id = "10101-2026", Type = "大风" }) == "id:1|10101-2026"
            && WeatherAlerted.Key("id:1", new WarningItem { Type = "大风", Level = "yellow", IssuedAt = Now }) == "id:1|大风|yellow|" + Now.ToString("O", CultureInfo.InvariantCulture));
        var record = new Dictionary<string, DateTimeOffset>();
        var clock = Now;
        check("Alerted: a warning not in the record is new and is kept until it expires",
            WeatherAlerted.See(record, first, clock.AddHours(6), clock) == WarningSeen.New && record[first] == clock.AddHours(6));
        check("Alerted: while its record runs it is known", WeatherAlerted.See(record, first, clock.AddHours(6), clock.AddHours(2)) == WarningSeen.Known);
        check("Alerted: an update that runs longer extends the record and is not new",
            WeatherAlerted.See(record, first, clock.AddHours(9), clock.AddHours(3)) == WarningSeen.Extended && record[first] == clock.AddHours(9));
        check("Alerted: the same office issuing the same event again after its record ran out is new",
            WeatherAlerted.See(record, first, clock.AddDays(3).AddHours(6), clock.AddDays(3)) == WarningSeen.New && record[first] == clock.AddDays(3).AddHours(6));
    }

    private static void English(Action<string, bool> check)
    {
        check("English summary", WeatherSummary.Sentence(Snapshot(yesterdayHigh: 11), Now, TemperatureUnit.Celsius) == "No rain in the next 24 hours. Down to 7°C tonight, 4°C warmer than yesterday.");
        var chinese = Snapshot(yesterdayHigh: 11);
        chinese.Summary = "今天多云";
        check("English summary: the source's Chinese sentence is left out", WeatherSummary.Sentence(chinese, Now, TemperatureUnit.Celsius) == "No rain in the next 24 hours. Down to 7°C tonight, 4°C warmer than yesterday.");
        check("English range", WeatherText.Range(7.2, 16, TemperatureUnit.Fahrenheit) == "45–61°F");
        check("English hours and clock", WeatherText.Hour(17) == "5 PM" && WeatherText.Hour(0) == "12 AM" && WeatherText.Clock(new DateTime(2026, 1, 1, 7, 2, 0)) == "7:02 AM");
        check("English warning count", WeatherText.WarningCount(3) == " +2");
        check("English warning name", WeatherText.WarningName(new WarningItem { Type = "Gale", Level = "yellow" }) == "Yellow warning: Gale");
        var nws = new WarningItem { Id = "urn:oid:2.49.0.1.840.0.abc.001.1", Type = "Small Craft Hazard", Level = "minor" };
        check("English: NWS warnings keep the event's own words whatever they end in", WeatherText.WarningName(nws) == "Small Craft Hazard");
        check("English wind on the scale", WeatherText.Wind(15, null, 270, null, WindUnit.Scale) == "W force 3");
    }

    private static void Settings(Action<string, bool> check)
    {
        // A day of background reading on a simulated clock (collapsed part and both alerts in use, located by Windows).
        int smooth = WeatherPlan.HeFengPerDay(MemoryMode.Smooth), balanced = WeatherPlan.HeFengPerDay(MemoryMode.Balanced), saver = WeatherPlan.HeFengPerDay(MemoryMode.Saver);
        Console.WriteLine($"QWeather requests a day: smooth {smooth}, balanced {balanced}, saver {saver}");
        check("Background reading: a day's QWeather requests stay well within 50,000 a month in every mode, the saver mode asking least",
            smooth * 31 < 50_000 && saver < balanced && balanced < smooth && WeatherPlan.Interval(MemoryMode.Saver, "hefeng") == TimeSpan.FromMinutes(30));
        var one = SettingsMigrations.Read("""{"AppVersion":"1.4.0-alpha.1","WeatherWidth":660,"WeatherHeight":360,"Weather":{"CitySources":{"auto":"hefeng","city/x":"hefeng"},"MutedWarningCities":["auto"],"CompactGlyph":false,"HeFengDailyLimit":10}}""");
        check("Weather settings: one source chosen for every place stays chosen; warnings muted for the location stay off; the old default size takes the new one",
            one.Weather.Source == "hefeng" && !one.Weather.Warnings && one.WeatherWidth == 760 && one.WeatherHeight == 350);
        var openMeteo = SettingsMigrations.Read("""{"Weather":{"Source":"openmeteo"}}""");
        var openMeteoCities = SettingsMigrations.Read("""{"AppVersion":"1.4.0-alpha.1","Weather":{"CitySources":{"auto":"openmeteo","city/x":"openmeteo"}}}""");
        check("Weather settings: Open-Meteo is no longer offered on its own, so a file that chose it reads as automatic",
            openMeteo.Weather.Source == WeatherSettings.AutoSource && openMeteoCities.Weather.Source == WeatherSettings.AutoSource);
        var trial = SettingsMigrations.Read("""{"AppVersion":"1.4.0-alpha.1","WeatherWidth":760,"WeatherHeight":330,"Profiles":[{"Values":{"WeatherWidth":660,"WeatherHeight":360}}]}""");
        check("Weather settings: the trial builds' default size takes the present one, in every profile",
            trial.WeatherWidth == 760 && trial.WeatherHeight == 350 && trial.Profiles[0].Values?["WeatherHeight"]?.GetValue<double>() == 350);
        var chosen = SettingsMigrations.Read("""{"AppVersion":"1.4.0-alpha.1","WeatherLayout":2,"WeatherWidth":760,"WeatherHeight":330}""");
        check("Weather settings: once the file is marked, 760 x 330 is a size the user chose and stays", chosen.WeatherHeight == 330);
        var partly = SettingsMigrations.Read("""{"AppVersion":"1.4.0-alpha.1","WeatherCities":[{"Name":"a","Latitude":1,"Longitude":1},{"Name":"b","Latitude":2,"Longitude":2}],"Weather":{"CitySources":{"city/a":"hefeng"}}}""");
        check("Weather settings: a city without a source of its own was automatic, so one source set for another city is not everyone's",
            partly.Weather.Source == WeatherSettings.AutoSource);
        var mixed = SettingsMigrations.Read("""{"AppVersion":"1.4.0-alpha.1","WeatherWidth":700,"WeatherHeight":360,"Weather":{"CitySources":{"auto":"openmeteo","city/x":"hefeng"},"MutedWarningCities":["city/x"]}}""");
        check("Weather settings: different sources go back to automatic; a chosen size is kept",
            mixed.Weather.Source == WeatherSettings.AutoSource && mixed.Weather.Warnings && mixed.WeatherWidth == 700);
        var fresh = new WeatherSettings();
        check("Weather settings: automatic stays automatic (the place decides: Xiaomi Weather in China, else Open-Meteo)", fresh.SourceFor(null) == WeatherSettings.AutoSource && fresh.SourceFor(new City("杭州", 30.27, 120.15)) == WeatherSettings.AutoSource);
        var noLocation = SettingsMigrations.Read("""{"Weather":{"UseLocation":false},"WeatherCities":[{"Name":"朝阳区 · 北京市","Latitude":39.9,"Longitude":116.4}],"WeatherSelected":-1}""");
        check("Weather settings: without the current location the first saved city is shown", noLocation.WeatherSelected == 0);
    }
}
