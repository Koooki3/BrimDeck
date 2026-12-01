namespace BrimDeck.Core;

// What a warning in force is to the record of those alerted (WeatherNotices keeps it in weather/alerted.json).
public enum WarningSeen
{
    // Not in the record, or its record ran out before now (the same office issuing the same event again days later): alerted.
    New,
    // In the record and still running: not alerted again.
    Known,
    // In the record, and an update runs it longer: kept known for as long, not alerted again.
    Extended
}

// The record of alerted warnings: which warnings are one, and whether one in force is new to it. Each warning's key is kept until
// the warning expires.
public static class WeatherAlerted
{
    // Whether a warning comes from the US National Weather Service (its identifiers are under the US's OID).
    public static bool FromNws(WarningItem warning) => warning.Id.Contains("urn:oid:2.49.0.1.840", StringComparison.Ordinal);

    // One warning however its text or expiry is revised: the source's number, else the place, kind, level and issue time.
    // The National Weather Service gives a warning a new number with each update, so its warnings are one by the place, the event
    // and the office that issued it (the warning's start is not among what the source passes on).
    public static string Key(string site, WarningItem warning)
    {
        if (FromNws(warning)) return string.Join("|", site, "nws", warning.Type, warning.Sender);
        return warning.Id.Length > 0 ? site + "|" + warning.Id
            : string.Join("|", site, warning.Type, warning.Level, warning.IssuedAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? warning.Title);
    }

    // Looks a warning in force up in the record at now and writes it there until it expires: a record that ran out before now is
    // a warning of the past, and this one is new.
    public static WarningSeen See(IDictionary<string, DateTimeOffset> record, string key, DateTimeOffset until, DateTimeOffset now)
    {
        if (record.TryGetValue(key, out var known) && known >= now)
        {
            if (until <= known) return WarningSeen.Known;
            record[key] = until;
            return WarningSeen.Extended;
        }
        record[key] = until;
        return WarningSeen.New;
    }
}
