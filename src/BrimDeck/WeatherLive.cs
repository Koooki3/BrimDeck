using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The background reading of the place the panel shows: the collapsed part's temperature, and the alerts (WeatherNotices), which need
// fresh warnings and minutes while the weather page is not open. One per selection, shared by the panels that ask for it
// (MainWindow.UpdateWeatherDemand). It asks only for the current conditions, the warnings and the minutes, through the same cache
// and request gate as the page, every 10 minutes (QWeather) or 15 (the others). All leases and timer callbacks run on the
// application dispatcher.
internal sealed class WeatherLive
{
    internal sealed record WarningDigest(WarningTone Tone, int Count, string Summary, DateTimeOffset? NextExpireAt);
    internal sealed record Reading(string Name, double Temperature, double? Feels, int? Code, bool Day, DateTimeOffset At)
    {
        public WarningDigest? Warning { get; init; }
        public double? WindKmh { get; init; }
    }
    internal sealed record Selection(City? City, string Source, string Host, int Generation);

    internal static WarningDigest? DigestOf(IEnumerable<WarningItem> warnings, DateTimeOffset now, DateTimeOffset? fetchedAt = null)
    {
        var active = WeatherText.Active(warnings, now, fetchedAt);
        if (active.Length == 0) return null;
        DateTimeOffset? nextExpiry = null;
        foreach (var w in active)
            if (w.ExpireTime is { } exp && (nextExpiry is null || exp < nextExpiry)) nextExpiry = exp;
        return new WarningDigest(
            WeatherText.Tone(active[0]),
            active.Length,
            WeatherText.WarningName(active[0]) + WeatherText.WarningCount(active.Length),
            nextExpiry);
    }
    private static readonly Dictionary<Selection, WeatherLive> Active = [];
    private static (City City, string Source, Reading Value)? _recent;
    private static (City City, DateTimeOffset At)? _lastLocation;
    private sealed record Saved(City City, string Source, Reading Value, DateTimeOffset? LocatedAt);
    private static string SavedPath => Path.Combine(WeatherFiles.Root, "weather", "compact-current.json");
    private static bool _restored;
    private bool _running;

    private static void Restore()
    {
        if (_restored) return;
        _restored = true;
        try
        {
            if (!File.Exists(SavedPath) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(SavedPath)) is not { City: not null, Value: not null } saved ||
                !double.IsFinite(saved.Value.Temperature) || saved.Value.At > DateTimeOffset.UtcNow.AddMinutes(5)) return;
            _recent ??= (saved.City, saved.Source, saved.Value);
            if (saved.LocatedAt is { } at) _lastLocation ??= (saved.City, at);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
    }

    internal static void Located(City city) => _lastLocation = (city, DateTimeOffset.UtcNow);

    private static void Save(City city, string source, Reading reading, DateTimeOffset? locatedAt)
    {
        string path = SavedPath;
        var saved = new Saved(city, source, reading, locatedAt);
        _ = Task.Run(() => WeatherFiles.WriteAtomic(path, JsonSerializer.Serialize(saved)));
    }

    internal static void Wake()
    {
        foreach (var live in Active.Values)
            if (!live._running) live.Schedule(TimeSpan.Zero);
    }

    internal static void FromDetails(City city, string source, WeatherSnapshot snapshot)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => FromDetails(city, source, snapshot));
            return;
        }
        if (snapshot.Current.ObservedAt is not { } at || snapshot.Temperature is not double temp || !double.IsFinite(temp)) return;
        var digest = DigestOf(snapshot.Warnings, WeatherClock.Now(snapshot), snapshot.FetchedAt);
        var reading = new Reading(city.Brief, temp, snapshot.Current.FeelsLike, snapshot.WeatherCode, snapshot.IsDay, at)
        {
            Warning = digest,
            WindKmh = snapshot.WindKmh
        };
        if (_recent is { } previous && previous.City == city && previous.Source == source && previous.Value.At > at && previous.Value.Warning == digest) return;
        _recent = (city, source, reading);
        bool shown = false;
        foreach (var live in Active.Values.ToArray())
        {
            if (live.Key.Source != source || (live.Key.City ?? live._located) != city) continue;
            shown = true;
            if (live.Latest?.At >= at && live.Latest?.Warning == digest) continue;
            live.Latest = reading;
            live.UpdateDisplay();
            live.Changed?.Invoke();
        }
        // A place the collapsed row shows is kept for the next start as its own readings are (Read): in the smooth mode with the
        // weather page on, it reads only through here. Another place the page shows does not replace it.
        if (shown) Save(city, source, reading, _lastLocation is { } located && located.City == city ? located.At : null);
    }

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Selection _selection;
    private Func<WeatherSettings> _settings;
    private event Action? Changed;
    private City? _located;
    private DateTimeOffset _locatedAt;
    private DateTimeOffset _next;
    internal Reading? Latest { get; private set; }
    internal Reading? Displayed { get; private set; }
    private DateTimeOffset _displayUntil;
    // How often it reads, by the memory mode: smooth every 10 minutes (QWeather) or 15 (the others), balanced every 15, saver every
    // 30; it locates every hour, every two in the saver mode.
    private static MemoryMode Mode => (System.Windows.Application.Current as App)?.Settings.MemoryMode ?? MemoryMode.Balanced;
    internal TimeSpan Interval => WeatherPlan.Interval(Mode, _selection.Source);
    private static TimeSpan LocateEvery => WeatherPlan.LocateEvery(Mode);

    private static Reading? CachedReading(Selection selection) =>
        _recent is { } cached && cached.City == (selection.City ?? _lastLocation?.City) && cached.Source == selection.Source
            ? cached.Value : null;

    internal static Reading? ForPreview(Selection selection)
    {
        Restore();
        return ChooseReading(selection.City ?? _lastLocation?.City, selection.Source, CachedReading(selection), DateTimeOffset.UtcNow, out _);
    }

    // Only the displayed value can come from the forecast. Latest and compact-current.json always keep the observation.
    internal static Reading? ChooseReading(City? city, string source, Reading? observation, DateTimeOffset now, out DateTimeOffset until)
    {
        until = DateTimeOffset.MaxValue;
        if (city is null || observation is null) return observation;
        WarningDigest? activeWarning = observation.Warning is { } w && (w.NextExpireAt is not { } wExp || wExp > now) ? w : null;
        Reading BaseReading() => activeWarning == observation.Warning ? observation : observation with { Warning = activeWarning };
        DateTimeOffset ClampUntil(DateTimeOffset candidate)
            => activeWarning?.NextExpireAt is { } exp && exp < candidate ? exp : candidate;

        until = ClampUntil(observation.At.AddHours(2));
        if (now < observation.At.AddHours(2)) return BaseReading();

        HourPoint? point = source is WeatherSettings.AutoSource or XiaomiSource.Id ? XiaomiSource.CachedHour(city, now) : null;
        WeatherSnapshot? snapshot = null;
        if (point is null) WeatherData.TryReadSnapshot(WeatherData.CacheKey(city, source), out snapshot);
        var local = now.ToOffset(point is not null ? TimeSpan.FromHours(8) : WeatherClock.Offset(snapshot?.TimeZoneId ?? city.TimeZoneId, city, now));
        var hour = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Offset);
        until = ClampUntil(hour.AddHours(1));
        string key = hour.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
        if (point?.Temperature is null)
            point = snapshot?.Hours.FirstOrDefault(h => h.Time == key && h.Temperature is { } t && double.IsFinite(t));
        if (point?.Temperature is not { } temperature || !double.IsFinite(temperature)) return BaseReading();
        bool day = WeatherPhenomenon.SolarIsDay(city.Latitude, city.Longitude, now);
        return new Reading(observation.Name, temperature, point.FeelsLike, point.Code, day, hour)
        {
            Warning = activeWarning,
            WindKmh = point.WindKmh ?? observation.WindKmh
        };
    }

    private void UpdateDisplay() => Displayed = ChooseReading(_selection.City ?? _located, _selection.Source, Latest, DateTimeOffset.UtcNow, out _displayUntil);
    internal Selection Key => _selection;

    private WeatherLive(Selection selection, Func<WeatherSettings> settings)
    {
        Restore();
        _selection = selection;
        _settings = settings;
        if (selection.City is null && _lastLocation is { } location)
        {
            _located = location.City;
            _locatedAt = location.At;
        }
        if (CachedReading(selection) is { } cached)
        {
            Latest = cached;
            _next = cached.At + Interval;
            if (selection.City is null && DateTimeOffset.UtcNow - _locatedAt >= LocateEvery) _next = default;
        }
        _timer.Tick += Tick;
        UpdateDisplay();
        Schedule(TimeSpan.Zero);
    }

    internal static WeatherLive Acquire(Selection key, Func<WeatherSettings> settings, Action changed)
    {
        if (!Active.TryGetValue(key, out var live)) Active[key] = live = new(key, settings);
        live._settings = settings;
        live.Changed += changed;
        return live;
    }

    internal void Release(Action changed)
    {
        Changed -= changed;
        if (Changed is not null) return;
        Active.Remove(_selection);
        _timer.Stop();
        _timer.Tick -= Tick;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private void Schedule(TimeSpan wait)
    {
        _timer.Interval = wait > TimeSpan.FromMilliseconds(50) ? wait : TimeSpan.FromMilliseconds(50);
        _timer.Start();
    }

    private async void Tick(object? sender, EventArgs args)
    {
        _timer.Stop();
        _running = true;
        var token = _lifetime.Token;
        var now = DateTimeOffset.UtcNow;
        try
        {
            if (_next > now) return;
            var settings = _settings();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
            request.CancelAfter(TimeSpan.FromSeconds(40));
            // What the cache holds is taken only when it is not about to expire: the next pass is set from this pass's start, while
            // the cache's entries are dated when their answers came back, so an entry kept as long as the interval would still be
            // in date by a few seconds and the reading would come up to date only every other pass.
            using var ahead = WeatherCache.Ahead(WeatherPlan.Ahead);
            if (_selection.City is null && (_located is null || now - _locatedAt >= LocateEvery))
            {
                var located = await WeatherData.LocateAsync(settings, request.Token);
                if (located is not null)
                {
                    if (_located != located) Latest = null;
                    _located = located;
                    _locatedAt = now;
                    _lastLocation = (located, now);
                }
            }
            var city = _selection.City ?? _located;
            if (city is not null && WeatherSources.Find(_selection.Source)?.CanServe(city, settings) == true)
            {
                var app = System.Windows.Application.Current as App;
                bool notices = app?.Settings.NoticesEnabled == true;
                // Only what is in use: the current conditions for a collapsed part showing the weather, the warnings and the minutes
                // for their alerts. Each is asked of the source that gives it for this place (WeatherSources.Owner: Xiaomi Weather or
                // Open-Meteo by Automatic, the US National Weather Service for a US place's warnings); a kind no source gives is not
                // asked for. In the smooth mode with the weather page on, the page's whole data is brought up to date too (each kind
                // by its own lifetime in the cache), so the page opens on current data.
                bool badge = app?.Decks.Any(deck => deck.ShowsWeatherBadge) == true;
                var need = new List<WeatherDomain>();
                if (badge) need.Add(WeatherDomain.Current);
                if (notices && settings.Warnings) need.Add(WeatherDomain.Warning);
                if (notices && settings.RainAlerts) need.Add(WeatherDomain.Minutely);
                if (app is not null && Mode == MemoryMode.Smooth && app.Settings.WeatherPage)
                {
                    var (snapshot, fresh) = await WeatherData.CurrentAsync(city, settings, _selection.Source, request.Token);
                    if (fresh) WeatherData.SaveSnapshot(WeatherData.CacheKey(city, _selection.Source), snapshot, _selection.City is null ? WeatherData.CacheKey(city, _selection.Source) : null);
                    need.Clear();
                }
                var (part, sources) = need.Count == 0 ? (null, []) : await WeatherAggregator.FetchPartAsync(city, settings, _selection.Source, need, request.Token);
                // A pass that ran to its end waits the interval, whatever it asked for (the current conditions below may set it too).
                _next = now + Interval;
                request.Token.ThrowIfCancellationRequested();
                if (app is not null && part is not null)
                {
                    var view = new WeatherSnapshot
                    {
                        Name = city.Name, FetchedAt = now, TimeZoneId = part.TimeZone ?? city.TimeZoneId ?? "", UtcOffsetMinutes = (int)Math.Round(Geo.UtcOffsetHours(city) * 60),
                        Current = part.Current ?? new(), Minutes = [.. part.Minutes ?? []], MinuteSummary = part.MinuteSummary ?? "", Warnings = [.. part.Warnings ?? []],
                        Sources = sources
                    };
                    WeatherNotices.Check(app, city, view);
                }
                WarningDigest? digest = part?.Warnings is not null ? DigestOf(part.Warnings, now, now) : Latest?.Warning;
                if (part?.Current is { Temperature: double temp } current && double.IsFinite(temp))
                {
                    var at = current.ObservedAt ?? now;
                    if (Latest is null || Latest.At <= at || Latest.Warning != digest)
                    {
                        Latest = new Reading(city.Brief, temp, current.FeelsLike, current.Code, current.IsDay ?? WeatherPhenomenon.SolarIsDay(city.Latitude, city.Longitude, now), at)
                        {
                            Warning = digest,
                            WindKmh = current.WindKmh
                        };
                        _recent = (city, _selection.Source, Latest);
                        Save(city, _selection.Source, Latest, _selection.City is null ? _locatedAt : null);
                    }
                    _next = now + Interval;
                }
                else if (Latest is not null && part?.Warnings is not null && Latest.Warning != digest)
                {
                    Latest = Latest with { Warning = digest };
                    _recent = (city, _selection.Source, Latest);
                    Save(city, _selection.Source, Latest, _selection.City is null ? _locatedAt : null);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        finally
        {
            _running = false;
            if (!token.IsCancellationRequested)
            {
                if (_next <= now) _next = now.AddMinutes(2);
                UpdateDisplay();
                Schedule((_next < _displayUntil ? _next : _displayUntil) - DateTimeOffset.UtcNow);
                Changed?.Invoke();
            }
        }
    }
}
