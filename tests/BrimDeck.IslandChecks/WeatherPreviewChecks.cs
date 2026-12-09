using System.IO;
using System.Text.Json;
using BrimDeck;
using BrimDeck.Core;

internal static class WeatherPreviewChecks
{
    internal static int Run()
    {
        string original = WeatherFiles.Root;
        string root = Path.Combine(Path.GetTempPath(), $"BrimDeck-weather-preview-{Guid.NewGuid():N}");
        string folder = Path.Combine(root, "weather");
        string file = Path.Combine(folder, "compact-current.json");
        WeatherFiles.UseRoot(root);
        try
        {
            var city = new City("Test city", 30, 120);
            var key = new WeatherLive.Selection(city, "openmeteo", "", 0);
            var now = DateTimeOffset.UtcNow;
            var stale = new WeatherLive.Reading(city.Name, 10, null, null, true, now.AddHours(-3));
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, JsonSerializer.Serialize(new { City = city, key.Source, Value = stale, LocatedAt = now }));
            var live = WeatherLive.Acquire(key, () => throw new InvalidOperationException("No refresh expected during this check."), Changed);
            if (live.Displayed != stale || WeatherLive.ForPreview(key) != stale)
                throw new InvalidOperationException("The collapsed bar or its preview lost the saved three-hour-old reading.");
            live.Release(Changed);

            WeatherLive.FromDetails(city, key.Source, new WeatherSnapshot { Current = new() { ObservedAt = now, Temperature = 17 } });
            live = WeatherLive.Acquire(key, () => throw new InvalidOperationException("Preview needs no live refresh."), Changed);
            if (live.Latest is not { Temperature: 17 })
                throw new InvalidOperationException("The collapsed bar did not pick up the newer reading.");
            live.Release(Changed);
            if (WeatherLive.ForPreview(key) is not { Temperature: 17 } ||
                WeatherLive.ForPreview(key with { City = null }) is not { Temperature: 17 })
                throw new InvalidOperationException("Preview lost the last valid reading after the live reader was released.");
            if (WeatherLive.ForPreview(key with { City = new City("Another city", 31, 121) }) is not null ||
                WeatherLive.ForPreview(key with { Source = "hefeng" }) is not null)
                throw new InvalidOperationException("Preview used weather for a different city or source.");
            // #496: the current location found again a few hundred metres off, or named while offline, still has its reading.
            WeatherLive.Located(new City("当前位置", 30.003, 120.002));
            if (WeatherLive.ForPreview(key with { City = null }) is not { Temperature: 17 })
                throw new InvalidOperationException("A second locating of the same place lost the reading.");
            WeatherLive.Located(new City("Another city", 31, 121));
            if (WeatherLive.ForPreview(key with { City = null }) is not null)
                throw new InvalidOperationException("The current location moved to another city but kept the old city's reading.");

            CheckForecast();
            Console.WriteLine("PASS: stale observations use only a matching cached hour and fresh observations take priority.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            WeatherFiles.UseRoot(original);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void Changed() { }

    private static void CheckForecast()
    {
        var city = new City("Kathmandu", 27.72, 85.32) { TimeZoneId = "Asia/Kathmandu" };
        var observed = new DateTimeOffset(2026, 12, 7, 22, 0, 0, TimeSpan.FromMinutes(345));
        var observation = new WeatherLive.Reading(city.Name, 12, 11, 2, false, observed);
        foreach (string source in new[] { "openmeteo", "hefeng" })
        {
            string key = WeatherData.CacheKey(city, source);
            var snapshot = new WeatherSnapshot { TimeZoneId = city.TimeZoneId, FetchedAt = observed,
                Hours = [new() { Time = "2026-12-08T00:00", Temperature = 15, FeelsLike = 14, Code = 61 },
                         new() { Time = "2026-12-08T01:00", Temperature = 16 }] };
            Directory.CreateDirectory(WeatherFiles.Snapshots);
            File.WriteAllText(Path.Combine(WeatherFiles.Snapshots, WeatherFiles.Name(key, ".json")), JsonSerializer.Serialize(new { Key = key, Value = snapshot }));
            WeatherLive.Reading? At(DateTimeOffset instant) => WeatherLive.ChooseReading(city, source, observation, instant.ToUniversalTime(), out _);
            var midnight = observed.AddHours(2);
            if (At(midnight.AddTicks(-1)) != observation || At(midnight) is not { Temperature: 15, Feels: 14, Code: 61, Day: false }
                || At(midnight.AddHours(1)) is not { Temperature: 16 } || At(midnight.AddHours(2)) != observation
                || WeatherLive.ChooseReading(city with { Latitude = 26 }, source, observation, midnight, out _) != observation
                || WeatherLive.ChooseReading(city, "other", observation, midnight, out _) != observation)
                throw new InvalidOperationException($"Incorrect observation or forecast selected for {source}.");
        }
    }
}
