# Weather

Search for saved cities in weather settings or select automatic location. Expand the source settings to choose providers separately for automatic location and each saved city. Weather details identify the sources actually used. The available providers are [QWeather](#qweather) and Open-Meteo; they differ in capability and whether configuration is required, and Open-Meteo works out of the box.

| View | Available information |
| --- | --- |
| Current temperature and live readings | Enable weather in a supported compact style, or open the weather details and read current conditions. |
| Changes ahead and trends | Minute precipitation, hourly and daily forecasts in the details. Historical weather and sun and moon times are shown where available. |
| Lifestyle indices | Activity-specific ratings and explanations. |
| Weather alerts | The alert title, severity and the issuing service’s description. |

## Weather details

The expanded weather page supports switching between **Classic** and **Dot matrix** styles under “Settings › Weather › When expanded › Weather style”:

- **Classic**: shows a large weather icon and the current temperature at the top, configurable live-readout cards beside it, and the forecast area below. The footer shows the data source and the time of the last successful update, and the city button in the header switches between saved cities.
- **Dot matrix**: pairs a recessed animated dot-matrix sky on the left (sun arc, phased moon and twinkling stars, drifting clouds, rain, snow, lightning, mist, wind, and pixel temperature/condition overlay; frame animation can be toggled in Settings and pauses automatically when hidden or under reduced motion) with city metrics, Live status (showing the city's local clock only for cities in another time zone so it never duplicates the island clock), multi-hour dot-glyph strip, and multi-day segmented temperature range bars on the right. Click the sky card to toggle lifestyle indices.

**Live-readout cards** show felt temperature, humidity, wind, pressure, air quality, cloud cover, gusts, dew point, precipitation, visibility and UV index. Cards can be hidden or rearranged under “Settings › Weather › When expanded › Conditions”, or dragged directly on the page.

Tap any readout card to switch the chart below to that variable’s hourly curve, and tap it again to return to temperature; tap the sunrise/sunset card to open the astronomy view with the day's arc and events. In the daily forecast the chart shows daily highs and lows.

**The forecast area** shows hourly (default) or daily forecasts: each column is a current or future hour or day with a weather icon, conditions name, and highs and lows (hourly columns also carry precipitation chance and air quality). A curve runs along the bottom of the panel (hourly temperature or daily highs and lows), and tapping the forecast area switches between hourly and daily. The forecast area scales down to the available height, collapsing the conditions name, the curve, and the icons in turn, and finally folding entirely, while always keeping the temperature and the time. It restores in the reverse order as the panel grows taller.

**Minute precipitation**: when rain is expected in the next two hours, a 24-cell strip appears above the forecast area, one cell per five minutes, with darker blue meaning heavier precipitation.

**Lifestyle indices**: tap the large weather icon in the top-left corner to switch the forecast area to lifestyle-index cards listing each activity’s rating and advice (for example Sports, Car washing and Dressing). Tap the same icon again to return to the forecast. Indices and their order are configured under “Settings › Weather › When expanded › Lifestyle indices”.

**Historical weather**: both QWeather and Open-Meteo provide roughly 10 days of recent daily history; switch between today and a past day to review it.

## When collapsed

With “Current weather” enabled under “Settings › Collapsed view › Content” for the notch or capsule styles, the collapsed state shows a weather badge. Its contents are chosen under “Settings › Weather › When collapsed”: whether to show the city, the weather icon (with an option for 7×7 dot-matrix icons) and the conditions name, and whether the temperature shows the actual temperature, the felt temperature, or nothing. When data is stale, the badge keeps only the city name and an em dash rather than showing outdated readings.

### How the collapsed badge updates

With weather shown while collapsed, BrimDeck quietly fetches that city's current conditions and alerts on a fixed schedule (see “Update and caching” below), so fresh readings are available without opening the weather page; it also refreshes immediately after waking from sleep. While the panel is expanded, the collapsed display pauses and the page's automatic refresh takes over. Each successful refresh of the details also writes current conditions back into the collapsed state, so the two never show inconsistent temperatures.

## Update and caching

- **Automatic refresh on the expanded page**: the weather page refreshes by itself every 15 minutes; the ring around the refresh button in the page header shows the countdown to the next refresh. Pressing the refresh button refetches right away, ignoring the cache validity. The collapsed badge updates every 10 minutes with QWeather and every 15 minutes with Open-Meteo; the data domains of both providers carry their own expiry (below).
- **Per-domain caching**: current conditions, hourly (30 minutes), daily and indices each have their own validity; BrimDeck prefers fresh cache entries to save requests. Concurrent requests for the same city and provider are issued only once.
- **Offline fallback**: if a refresh fails, the details page keeps showing the last successful weather, with the footer noting it is cached; offline it silently uses the local cache.
- **Local cache cleanup**: weather data and hourly history are stored in the local disk cache (see “Sources and usage” below); entries unused for 14 days are cleaned up automatically.

## Receive weather alerts

1. Select **QWeather** for the target city or automatic location and configure its API host and key. The Open-Meteo integration does not supply warnings.
2. Enable BrimDeck notifications and turn on **Alerts** in the city row. Automatic location has its own switch. Turning a row off silences its notifications while keeping warnings visible in weather details. To receive alerts while the deck is collapsed, enable weather in a supported compact style.
3. When the weather details refresh, a city in settings refreshes, or the compact weather display updates, BrimDeck sends valid warnings to the notification center. Notifications identify the city. The notification center deduplicates matching warnings for the same city, while changes in severity or content can trigger another notification.

Delivery follows weather refreshes. There is no independent alert polling when the weather details are closed and no weather is shown while collapsed. Presentation and quiet behavior follow your [notification settings](notices.md). In the weather details, the summary card shows the highest active severity, and tapping it reveals each warning’s title, severity and text; alerts disappear automatically once they have expired.

## Sources and usage

QWeather conditions normally update every 10 minutes and the Open-Meteo collapsed badge every 15 minutes. QWeather settings show API usage and allow daily and monthly limits. Enter 0 for an unlimited budget. Available fields depend on regional coverage, API access and remaining quota. Details may show the last successful weather snapshot if a refresh fails.

### QWeather

- API host and key are required. To get started, register an account on the [QWeather console](https://console.qweather.com), complete the individual-developer verification, create an application and obtain an API key, then fill it in under Settings, where a connectivity test is available (it counts against quota). The free subscription plan covers BrimDeck’s daily usage; a premium plan with bound API access is only needed for an upgraded host (for example a more available API host).
- Supports all weather domains: current, hourly, daily, air quality, history, minute precipitation, warnings and lifestyle indices.
- The daily forecast axis is filled by China Weather when inside the mainland and by Open-Meteo abroad, so the calendar stays continuous even when some days have no data.
- Air quality shows AQI (standard chosen for the region), PM2.5, PM10 and the dominant pollutant, plus an hourly AQI trend.

### Open-Meteo

- Free, with no registration or configuration; also usable for automatic location.
- Supports current, hourly, daily, air quality, history and minute precipitation, but not warnings or lifestyle indices.
- Uses the same display for daily and hourly as QWeather; missing items are simply left empty.

### Automatic location

Automatic location is resolved in a tiered way and never pretends to be more precise than it is:

1. Windows system location is used (GPS, Wi-Fi positioning, from ten meters to a few hundred). With QWeather configured, coordinates are reverse-geocoded down to the district, showing the full “district · city · province” name.
2. When the system only offers IP-level accuracy (error over 2 kilometers), reverse geocoding keeps only the city and province, dropping the district.
3. IP location (city level) is used only when system location is unavailable.

The automatic-location city shows the name of its last successful fix; if locating fails it keeps “Current location” and continues fetching for the last successfully located city.