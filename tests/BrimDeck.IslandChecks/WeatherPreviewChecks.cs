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
            var key = new WeatherLive.Selection(city, "open-meteo", "", 0);
            var now = DateTimeOffset.UtcNow;
            var stale = new WeatherLive.Reading(city.Name, 10, null, null, true, now.AddHours(-3));
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, JsonSerializer.Serialize(new { City = city, key.Source, Value = stale, LocatedAt = now }));
            if (WeatherLive.ForPreview(key) is not null)
                throw new InvalidOperationException("Preview uses expired weather.");

            WeatherLive.FromDetails(city, key.Source, new WeatherSnapshot { Current = new() { ObservedAt = now, Temperature = 17 } });
            var live = WeatherLive.Acquire(key, () => throw new InvalidOperationException("Preview needs no live refresh."), Changed);
            live.Release(Changed);
            if (WeatherLive.ForPreview(key) is not { Temperature: 17 } ||
                WeatherLive.ForPreview(key with { City = null }) is not { Temperature: 17 })
                throw new InvalidOperationException("Preview lost the last valid reading after the live reader was released.");
            if (WeatherLive.ForPreview(key with { City = new City("Another city", 31, 121) }) is not null ||
                WeatherLive.ForPreview(key with { Source = "hefeng" }) is not null)
                throw new InvalidOperationException("Preview used weather for a different city or source.");

            Console.WriteLine("PASS: the preview uses matching fresh weather after release and ignores expired or unrelated readings.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            WeatherFiles.UseRoot(original);
            if (File.Exists(file)) File.Delete(file);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    private static void Changed() { }
}
