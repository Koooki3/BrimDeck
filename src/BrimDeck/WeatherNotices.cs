using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

internal static class WeatherNotices
{
    // The notice center deduplicates by location ID (or full city name), warning content and expiry.
    internal static void PostWarnings(App app, City city, City? selection, IEnumerable<WarningItem> warnings)
    {
        if (!app.Settings.NoticesEnabled || !app.Settings.Weather.WarningsEnabled(selection)) return;
        var now = DateTimeOffset.Now;
        string appKey = NoticeKeys.Internal("weather");
        string site = string.IsNullOrWhiteSpace(city.LocationId) ? "name:" + city.Name : "id:" + city.LocationId;
        foreach (var warning in warnings)
        {
            if (warning.ExpireTime is { } expiry && expiry <= now) continue;
            string identity = string.Join("|", site, warning.Type, warning.Level, warning.Title, warning.Text,
                warning.ExpireTime?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "");
            var key = "weather:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
            app.Notices.Post(new NoticeInput
            {
                Origin = NoticeOrigin.Internal,
                AppKey = appKey,
                AppName = Loc.T("天气", "Weather"),
                InstanceKey = key,
                EventId = key,
                Title = string.IsNullOrWhiteSpace(warning.Level)
                    ? warning.Title
                    : Loc.T("气象预警", "Weather alert") + "·" + warning.Level + " " + warning.Title,
                Body = warning.Text,
                Context = city.Brief,
                Category = NoticeCategory.Warning,
                CreatedAt = now
            });
        }
    }
}
