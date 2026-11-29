using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// Replaying a toast's own activation when the user opens an application from a notice: which schemes are opened, which
// activation types are replayed, and the switch (off by default, absent from old settings files).
internal static class ToastActivationTests
{
    private const string App = "TelegramMessengerLLP.TelegramDesktop";

    internal static void Run(Action<string, bool> check)
    {
        Schemes(check);
        Plans(check);
        Parsing(check);
        Ids(check);
        Kept(check);
    }

    // What a notice keeps of its toast, and that it is kept with the notice: by the hub, through updates and in the saved history.
    private static void Kept(Action<string, bool> check)
    {
        check("A toast's launch is kept trimmed", ToastActivation.Kept(new ToastLaunch("  tg://x  ", " protocol ")) == new ToastLaunch("tg://x", "protocol"));
        check("Nothing is kept without a launch string that can be passed on", ToastActivation.Kept(null) is null && ToastActivation.Kept(new ToastLaunch(" ", "protocol")) is null
            && ToastActivation.Kept(new ToastLaunch("a\nb", "")) is null && ToastActivation.Kept(new ToastLaunch(new string('a', ToastActivation.MaxLaunch + 1), "")) is null);

        var t0 = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        var link = new ToastLaunch("ntqq-notification://externalCommand?subcmd=openExternalWindow;peerUid=1;peerName=A B;", "protocol");
        NoticeInput Input(string key, ToastLaunch? launch) => new() { Origin = NoticeOrigin.Windows, AppKey = "windows:QQ", AppName = "QQ", AppId = "QQ", InstanceKey = key, Title = "群", Body = "消息", Launch = launch };
        var hub = new NoticeHub();
        var notice = hub.Receive(Input("windows:QQ:7:1", link), t0).Notice!;
        check("A notice keeps its toast's launch", notice.Launch == link);
        hub.Receive(Input("windows:QQ:7:1", null) with { Body = "又一条" }, t0.AddSeconds(5));
        check("An update whose toast could not be read keeps the launch", notice.Launch == link);
        var newer = link with { Launch = link.Launch + "x=1;" };
        hub.Receive(Input("windows:QQ:7:1", newer) with { Body = "第三条" }, t0.AddSeconds(9));
        check("An update with its own launch takes it", notice.Launch == newer);

        var folder = Path.Combine(Path.GetTempPath(), "brimdeck-toast-" + Guid.NewGuid().ToString("N"));
        try
        {
            var history = new NoticeHistory(folder, new NoticeHistory.PlainProtector());
            var plain = new Notice { AppKey = "cli:a", Title = "x", ReceivedAt = t0, UpdatedAt = t0 };
            history.Save([notice, plain], []);
            check("The launch is saved with the notice and read back", history.Load(out var back, out _) == NoticeHistoryState.Loaded
                && back.Single(n => n.Id == notice.Id).Launch == newer && back.Single(n => n.Id == plain.Id).Launch is null);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static void Schemes(Action<string, bool> check)
    {
        // As Windows' notification center opens a toast's link: any scheme, any character but a control character.
        (string Text, bool Opens)[] table =
        [
            ("https://example.com/a?b=c", true), ("http://example.com", true), ("HTTPS://EXAMPLE.COM/x", true), ("  https://example.com/x  ", true),
            ("tg://resolve?domain=durov", true), ("discord://-/channels/1/2", true), ("TG://resolve?domain=x", true), ("mailto:a@example.com", true),
            ("whatsapp://send?phone=1", true), ("https://example.com/%E4%B8%AD%20x", true),
            ("ntqq-notification://externalCommand?subcmd=openExternalWindow;peerUid=721185120;peerName=More Code|源头{站} 交流群^`<测>;chatType=2;", true),
            ("file:///C:/Windows/System32/calc.exe", true), ("javascript:alert(1)", true), ("ms-settings:privacy", true), ("search-ms:query=x", true),
            ("tg://a b", true), ("tg://a\"b", true), ("tg://a|b", true), ("tg://a^b", true), ("tg://a\\b", true), ("tg://a<b>", true), ("tg://{x}", true),
            ("https:/example.com", true), ("https://", true),
            ("", false), ("   ", false), ("not a uri", false), ("C:\\Windows\\System32\\calc.exe", false), ("\\\\host\\share\\x.exe", false),
            ("/just/a/path", false), ("tg:", false), (":x", false), ("1http://x", false), ("t://x", false), ("scheme_with_underscore://x", false),
            ("tg://a\tb", false), ("tg://a\nb", false), ("tg://x\u0000y", false), ("tg://x\u007fy", false),
            ("tg://" + new string('a', 3000), false), ("tg://" + new string('a', 2000), true)
        ];
        foreach (var (text, opens) in table)
            check($"Toast link {Short(text)} is {(opens ? "opened" : "refused")}", (ToastActivation.ProtocolUri(text) is not null) == opens);
        check("A link is returned trimmed and otherwise as the toast wrote it", ToastActivation.ProtocolUri("  tg://resolve?domain=x  ") == "tg://resolve?domain=x");
        check("No link text is refused", ToastActivation.ProtocolUri(null) is null);
    }

    private static string Short(string text) => text.Length > 40 ? $"({text.Length} chars)" : "'" + text.Replace("\n", "\\n").Replace("\t", "\\t").Replace("\0", "\\0") + "'";

    private static void Plans(Action<string, bool> check)
    {
        static ToastLaunch T(string launch, string type = "") => new(launch, type);
        check("Off: nothing is replayed", ToastActivation.Decide(false, T("tg://x", "protocol"), App, true).Kind == ToastActivationKind.Fallback);
        check("No toast read: start the application only", ToastActivation.Decide(true, null, App, true).Kind == ToastActivationKind.Fallback);
        check("An empty launch string: start the application only", ToastActivation.Decide(true, T("  ", "protocol"), App, true).Kind == ToastActivationKind.Fallback
            && ToastActivation.Decide(true, T(""), App, true).Kind == ToastActivationKind.Fallback);
        var protocol = ToastActivation.Decide(true, T("tg://resolve?domain=x", "protocol"), App, false);
        check("A protocol toast opens its link, packaged or not", protocol is { Kind: ToastActivationKind.Protocol, Uri: "tg://resolve?domain=x" }
            && ToastActivation.Decide(true, T("https://a.example/x", "Protocol"), App, true).Kind == ToastActivationKind.Protocol);
        check("A protocol toast whose launch is not a link starts the application only", ToastActivation.Decide(true, T("C:\\x.exe", "protocol"), App, true).Kind == ToastActivationKind.Fallback
            && ToastActivation.Decide(true, T("a\nb://x", "protocol"), App, true).Kind == ToastActivationKind.Fallback);
        check("A protocol toast opens a link of any scheme, as the notification center does", ToastActivation.Decide(true, T("ms-settings:privacy", "protocol"), App, true).Kind == ToastActivationKind.Protocol);
        var package = ToastActivation.Decide(true, T("action=open&peer=1&msg=2"), App, true);
        check("A foreground toast of a packaged application launches it with the launch string", package is { Kind: ToastActivationKind.PackageLaunch, Arguments: "action=open&peer=1&msg=2" });
        check("An explicit foreground type is the same", ToastActivation.Decide(true, T("x=1", "foreground"), App, true).Kind == ToastActivationKind.PackageLaunch
            && ToastActivation.Decide(true, T("x=1", " FOREGROUND "), App, true).Kind == ToastActivationKind.PackageLaunch);
        check("A desktop application is started as before (COM activation is not used)", ToastActivation.Decide(true, T("x=1"), App, false).Kind == ToastActivationKind.Fallback);
        check("Background and system activations are not replayed", ToastActivation.Decide(true, T("x=1", "background"), App, true).Kind == ToastActivationKind.Fallback
            && ToastActivation.Decide(true, T("dismiss", "system"), App, true).Kind == ToastActivationKind.Fallback && ToastActivation.Decide(true, T("x", "bogus"), App, true).Kind == ToastActivationKind.Fallback);
        check("An application id that could carry switches is not launched with arguments", ToastActivation.Decide(true, T("x=1"), "-evil", true).Kind == ToastActivationKind.Fallback
            && ToastActivation.Decide(true, T("x=1"), "a/b", true).Kind == ToastActivationKind.Fallback && ToastActivation.Decide(true, T("x=1"), "", true).Kind == ToastActivationKind.Fallback);
        check("A very long launch string is not passed on", ToastActivation.Decide(true, T(new string('a', ToastActivation.MaxLaunch + 1)), App, true).Kind == ToastActivationKind.Fallback
            && ToastActivation.Decide(true, T(new string('a', ToastActivation.MaxLaunch)), App, true).Kind == ToastActivationKind.PackageLaunch);
        check("A launch string with a control character is not passed on", ToastActivation.Decide(true, T("a\u0000b"), App, true).Kind == ToastActivationKind.Fallback
            && ToastActivation.Decide(true, T("a\r\nb"), App, true).Kind == ToastActivationKind.Fallback);
        check("Arguments are passed as one string, whatever they contain", ToastActivation.Decide(true, T("a b \"c\" & d"), App, true).Arguments == "a b \"c\" & d");
    }

    private static void Parsing(Action<string, bool> check)
    {
        var toast = ToastActivation.ParseToast("""<toast launch="action=open&amp;peer=7" activationType="protocol"><visual><binding template="ToastGeneric"><text>hi</text></binding></visual></toast>""");
        check("The toast's launch and activation type are read", toast is { Launch: "action=open&peer=7", ActivationType: "protocol" });
        check("Missing attributes read as empty", ToastActivation.ParseToast("<toast><visual/></toast>") is { Launch: "", ActivationType: "" });
        check("Only a launch on the root element counts", ToastActivation.ParseToast("""<toast><actions><action launch="x" arguments="y"/></actions></toast>""") is { Launch: "" });
        check("Text that is not a toast is refused", ToastActivation.ParseToast("<notoast launch=\"x\"/>") is null && ToastActivation.ParseToast("not xml") is null
            && ToastActivation.ParseToast("") is null && ToastActivation.ParseToast(null) is null);
        check("A document type declaration is refused", ToastActivation.ParseToast("""<!DOCTYPE toast [<!ENTITY x "y">]><toast launch="&x;"/>""") is null);
    }

    private static void Ids(Action<string, bool> check)
    {
        check("The notification id is read from the notice's key", ToastActivation.NotificationId($"windows:{App}:42:638000000000000000", App) == 42);
        check("A key of another application or another shape gives none", ToastActivation.NotificationId($"windows:Other:42:1", App) is null
            && ToastActivation.NotificationId("wsl:x:42", App) is null && ToastActivation.NotificationId($"windows:{App}:x:1", App) is null
            && ToastActivation.NotificationId($"windows:{App}:-1:1", App) is null && ToastActivation.NotificationId($"windows:{App}:1", App) is null);
    }
}
