using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The weather's two alerts, as notices of BrimDeck's own that show once on the island: a new warning for the place the panel shows,
// and precipitation starting within two hours (from the minutes; a source without them gives no rain alert). Each runs after every
// fetch of the panel's place, by the page or in the background (WeatherLive), and only for that place.
internal static class WeatherNotices
{
    private static readonly string AppKey = NoticeKeys.Internal("weather");

    // What was alerted, kept in weather/alerted.json so that neither a restart nor a deleted notice brings an alert back: the
    // warnings given (each until it expires, a day after its issue when it gives no expiry), the places whose warnings were
    // looked at once (warnings in force when a place is first looked at, after choosing another city, are not new), and the
    // places whose current spell of precipitation was alerted (until two dry hours lie ahead again).
    private sealed class Record
    {
        public Dictionary<string, DateTimeOffset> Warnings { get; set; } = new(StringComparer.Ordinal);
        public HashSet<string> Places { get; set; } = new(StringComparer.Ordinal);
        public HashSet<string> Rain { get; set; } = new(StringComparer.Ordinal);
    }
    private static Record? _record;
    private static string RecordPath => System.IO.Path.Combine(WeatherFiles.Root, "weather", "alerted.json");
    private static Record Alerted
    {
        get
        {
            if (_record is not null) return _record;
            try { _record = System.IO.File.Exists(RecordPath) ? System.Text.Json.JsonSerializer.Deserialize<Record>(System.IO.File.ReadAllText(RecordPath)) : null; }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
            return _record ??= new Record();
        }
    }
    private static void SaveRecord()
    {
        var now = DateTimeOffset.Now;
        foreach (var key in Alerted.Warnings.Where(pair => pair.Value < now).Select(pair => pair.Key).ToList()) Alerted.Warnings.Remove(key);
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(RecordPath)!);
            System.IO.File.WriteAllText(RecordPath, System.Text.Json.JsonSerializer.Serialize(Alerted));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    // Whether city is the place the panel shows: the chosen saved city, or, with none chosen, the located one.
    private static bool Shown(App app, City city)
    {
        var settings = app.Settings;
        return settings.WeatherSelected < 0 || settings.WeatherSelected >= settings.WeatherCities.Count || settings.WeatherCities[settings.WeatherSelected] == city;
    }

    internal static void Check(App app, City city, WeatherSnapshot snapshot)
    {
        if (!Shown(app, city)) return;
        if (snapshot.Sources.ContainsKey(nameof(WeatherDomain.Warning))) PostWarnings(app, city, snapshot.Warnings);
        CheckRain(app, city, snapshot);
    }

    // A warning is given once (Record); those in force when the place is first looked at are taken as known.
    internal static void PostWarnings(App app, City city, IEnumerable<WarningItem> warnings)
    {
        if (!app.Settings.NoticesEnabled || !app.Settings.Weather.Warnings || !Shown(app, city)) return;
        var now = DateTimeOffset.Now;
        string site = string.IsNullOrWhiteSpace(city.LocationId) ? "name:" + city.StorageKey() : "id:" + city.LocationId;
        bool first = Alerted.Places.Add(site);
        bool changed = first;
        foreach (var warning in WeatherText.Active(warnings, now))
        {
            // Which warnings are one, and whether this one is new (WeatherAlerted): a record that ran out is no longer known.
            string identity = WeatherAlerted.Key(site, warning);
            var until = warning.ExpireTime ?? (warning.IssuedAt ?? now).AddDays(1);
            var seen = WeatherAlerted.See(Alerted.Warnings, identity, until, now);
            if (seen == WarningSeen.Known) continue;
            changed = true;
            if (seen == WarningSeen.Extended || first) continue;
            var key = "weather:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
            var tone = WeatherText.Tone(warning);
            app.Notices.Post(new NoticeInput
            {
                Origin = NoticeOrigin.Internal, AppKey = AppKey, AppName = Loc.T("天气", "Weather"), IconRef = "glyph:warning",
                InstanceKey = key, EventId = key,
                Title = WeatherText.WarningName(warning), Body = warning.Text, Context = city.Brief,
                Category = NoticeCategory.Warning, Level = NoticeLevel.Glow, CreatedAt = now,
                Glow = Swatch(tone), Ink = Ink(tone)
            });
        }
        if (changed) SaveRecord();
    }

    private static void CheckRain(App app, City city, WeatherSnapshot snapshot)
    {
        var now = WeatherClock.Now(snapshot);
        // Minutes that do not reach now say nothing: the record stays as it is.
        if (WeatherSummary.Outlook(snapshot, now) is not { } rain) return;
        string place = city.StorageKey();
        if (!rain.Any)
        {
            // Dry for the two hours the minutes cover, every bar with data: the spell is over.
            if (rain.Bars.All(bar => !double.IsNaN(bar)) && Alerted.Rain.Remove(place)) SaveRecord();
            return;
        }
        // Precipitation under way, or alerted already: this spell is known.
        if (rain.Raining || !Alerted.Rain.Add(place)) { if (Alerted.Rain.Add(place)) SaveRecord(); return; }
        SaveRecord();
        if (!app.Settings.NoticesEnabled || !app.Settings.Weather.RainAlerts) return;
        app.Notices.Post(new NoticeInput
        {
            Origin = NoticeOrigin.Internal, AppKey = AppKey, AppName = Loc.T("天气", "Weather"), IconRef = "glyph:cloud",
            InstanceKey = "weather:rain:" + place, Title = WeatherSummary.RainAlert(rain), Context = city.Brief,
            Category = NoticeCategory.Info, Level = NoticeLevel.Glow, CreatedAt = DateTimeOffset.Now, Unlisted = true,
            Glow = NoticeStyle.Swatches[0], Ink = "accent"
        });
    }

    // The island's backlight for a warning: the notices' blue, orange (yellow and orange warnings) and red swatches.
    internal static string Swatch(WarningTone tone) => tone switch
    {
        WarningTone.Red => NoticeTones.Error,
        WarningTone.Yellow or WarningTone.Orange => NoticeTones.Warning,
        _ => NoticeStyle.Swatches[0]
    };

    // The color of a warning's words: the theme's accent, caution and danger, and the notices' orange for orange warnings.
    internal static string Ink(WarningTone tone) => tone switch
    {
        WarningTone.Yellow => "caution", WarningTone.Orange => NoticeTones.Warning, WarningTone.Red => "danger", _ => "accent"
    };
}
