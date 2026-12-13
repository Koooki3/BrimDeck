using System.IO;
using System.Xml;
using System.Xml.Linq;
using BrimDeck.Core.Notices;

namespace BrimDeck.Native;

// The picture a Windows notification shows beside its text (QQ puts the contact's or the group's avatar there, as
// placement="appLogoOverride"). UserNotificationListener gives a notification's text only; Windows keeps the notification's whole
// toast in the user's notification database, which is read here, read only, for that one notification. Only a picture on a
// local drive is taken (NoticeIntake.IconRef); NoticeIcons checks it again when reading it. The same database also says which
// application a notification was filed under, for a sender Windows does not name otherwise (Sender).
internal static class WindowsToastPicture
{
    private static readonly DesktopSources Sqlite = new();

    private static string Database => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Notifications", "wpndatabase.db");

    // Each GetNotification miss can be more expensive than the probe interval. One indexed
    // range read checks all candidate ids, without loading any payload or waiting on a writer.
    // Recheck on every probe, since Windows can still be committing the new row.
    internal static IReadOnlySet<uint>? Candidates(uint newest)
    {
        try
        {
            long end = (long)newest + WindowsNoticePace.WideIds;
            var rows = Sqlite.QueryDatabase(Database,
                FormattableString.Invariant($"SELECT Id FROM Notification WHERE Id > {newest} AND Id <= {end} AND Type NOT IN ('tile','badge')"),
                busyMilliseconds: 0);
            if (rows is null) return null;
            var ids = new HashSet<uint>();
            foreach (var row in rows)
            {
                if (!uint.TryParse(row[0], out uint id)) return null;
                ids.Add(id);
            }
            return ids;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        { return null; }
    }

    // The application id Windows filed this notification under (its handler's PrimaryId), for a notification whose AppInfo Windows
    // does not give; Windows' notification center names such a sender by this id. Null when the database has no notification
    // with this id, or one that arrived at another time than the one read (created; ArrivalTime is a FILETIME, measured
    // 2026-11-23 to equal UserNotification.CreationTime).
    public static string? Sender(uint id, DateTimeOffset? created)
    {
        var rows = Sqlite.QueryDatabase(Database,
            $"SELECT h.PrimaryId, n.ArrivalTime FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Id = {id} LIMIT 1");
        if (rows is not [{ } row, ..] || row[0] is not { Length: > 0 } sender || sender.Any(char.IsControl)) return null;
        if (created is { } at && long.TryParse(row[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long arrival)
            && arrival > 0 && (DateTimeOffset.FromFileTime(arrival) - at).Duration() > TimeSpan.FromMinutes(2)) return null;
        return sender;
    }

    // The toast's XML as Windows keeps it, or null. Read once as the notification arrives (its picture, FromToast, and what a
    // click on it does, ToastActivation), and again when the user opens the application from the notice.
    public static string? Payload(uint id, string appUserModelId)
    {
        var rows = Sqlite.QueryDatabase(Database,
            $"SELECT n.Payload FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId WHERE n.Id = {id} AND h.PrimaryId = '{appUserModelId.Replace("'", "''")}' LIMIT 1");
        return rows is [{ } row, ..] && row[0] is { Length: > 0 } payload ? payload : null;
    }

    private static readonly XmlReaderSettings XmlSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    // The picture's reference in a toast: the app logo override if there is one, else the first image of the toast's visual.
    internal static string? FromToast(string payload) => ParseToast(payload).Picture;

    // Parses the toast XML once for both its picture and its launch attributes.
    internal static (string? Picture, ToastLaunch? Launch) ParseToast(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > (1 << 20)) return (null, null);
        try
        {
            using var reader = XmlReader.Create(new StringReader(payload), XmlSettings);
            var doc = XDocument.Load(reader);
            XElement? overrideImage = null, plainImage = null;
            foreach (var img in doc.Descendants("image"))
            {
                var placement = (string?)img.Attribute("placement");
                if (placement == "appLogoOverride") { overrideImage = img; break; }
                if (placement is null && plainImage is null) plainImage = img;
            }
            var picture = NoticeIntake.IconRef((string?)(overrideImage ?? plainImage)?.Attribute("src"), NoticeOrigin.Windows, null);
            ToastLaunch? launch = null;
            if (doc.Root is { } root && string.Equals(root.Name.LocalName, "toast", StringComparison.OrdinalIgnoreCase))
                launch = ToastActivation.Kept(new ToastLaunch((string?)root.Attribute("launch") ?? "", (string?)root.Attribute("activationType") ?? ""));
            return (picture, launch);
        }
        catch (XmlException) { return (null, null); }
    }
}
