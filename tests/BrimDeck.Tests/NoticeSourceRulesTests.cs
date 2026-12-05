using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;

// A notice's menu on the notices page changes its source's switches as the source's row in the settings does
// (NoticeSourceRules), and marks a notice unread (NoticeHub.MarkUnviewed).
internal static class NoticeSourceRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    public static void Run(Action<string, bool> check)
    {
        Pages(check);
        Receiving(check);
        Island(check);
        Listing(check);
        Unread(check);
    }

    private static void Pages(Action<string, bool> check)
    {
        var settings = new DeckSettings();
        var mailbox = new MailAccount { Provider = "qq", Address = "someone@qq.com" };
        settings.MailAccounts.Add(mailbox);
        check("row menu: a Windows application, a taskbar-flash chat and a program have their row on the apps page",
            NoticeSourceRules.PageOf(settings, "windows:QQ", false) == NoticeSourcePage.Apps
            && NoticeSourceRules.PageOf(settings, "flash:wechat", false) == NoticeSourcePage.Apps
            && NoticeSourceRules.PageOf(settings, "cli:backup", false) == NoticeSourcePage.Apps
            && NoticeSourceRules.PageOf(settings, "wsl:Ubuntu:make", false) == NoticeSourcePage.Apps);
        check("row menu: a mailbox has its row on the mail page", NoticeSourceRules.PageOf(settings, mailbox.AppKey, false) == NoticeSourcePage.Mail);
        check("row menu: an agent's hook, BrimDeck's own features and an unnamed Windows sender have none",
            NoticeSourceRules.PageOf(settings, "cli:claude", true) == NoticeSourcePage.None
            && NoticeSourceRules.PageOf(settings, NoticeKeys.Internal("weather"), false) == NoticeSourcePage.None
            && NoticeSourceRules.PageOf(settings, NoticeKeys.UnknownWindowsApp, false) == NoticeSourcePage.None);
        check("row menu: an agent's hook is known by its harness's name", BrimDeck.Core.Agents.AgentHarnesses.All.All(h => NoticeSourceRules.AgentSource([], NoticeKeys.Cli(null, h.Name)))
            && NoticeSourceRules.AgentSource([new NoticeKnownApp { Key = "cli:tool", Agent = true }], "cli:tool")
            && !NoticeSourceRules.AgentSource([new NoticeKnownApp { Key = "cli:tool" }], "cli:tool"));
    }

    private static void Receiving(Action<string, bool> check)
    {
        var settings = new DeckSettings();
        // An application with no rule yet: stopping it adds its rule, switched off, so the settings list it.
        NoticeSourceRules.SetReceives(settings, "windows:Some.App", "Some App", false);
        var rule = settings.NoticeRule("windows:Some.App");
        check("row menu: stopping an unlisted application adds it to the list with receiving off",
            rule is { Enabled: false, Name: "Some App" } && !settings.NoticeReceives("windows:Some.App") && !NoticeSourceRules.Receives(settings, "windows:Some.App"));
        NoticeSourceRules.SetReceives(settings, "windows:Some.App", "Some App", true);
        check("row menu: receiving it again keeps it listed", settings.NoticeRule("windows:Some.App") is { Enabled: true } && settings.NoticeReceives("windows:Some.App"));

        // A common app already listed: its own row's switch.
        settings.NoticeApps.Add(new NoticeAppRule { Key = "flash:wechat", Name = "微信" });
        NoticeSourceRules.SetReceives(settings, "flash:wechat", "微信", false);
        check("row menu: a common app's own switch goes off, with no second rule",
            settings.NoticeApps.Count(r => r.Key == "flash:wechat") == 1 && !settings.NoticeReceives("flash:wechat"));

        var mailbox = new MailAccount { Provider = "qq", Address = "someone@qq.com" };
        settings.MailAccounts.Add(mailbox);
        NoticeSourceRules.SetReceives(settings, mailbox.AppKey, "someone@qq.com", false);
        check("row menu: stopping a mailbox switches the mailbox off, with no rule", !mailbox.Enabled && settings.NoticeRule(mailbox.AppKey) is null
            && !NoticeSourceRules.Receives(settings, mailbox.AppKey));
    }

    private static void Island(Action<string, bool> check)
    {
        var settings = new DeckSettings();
        var mailbox = new MailAccount { Provider = "qq", Address = "someone@qq.com" };
        settings.MailAccounts.Add(mailbox);
        NoticeSourceRules.SetOnIsland(settings, mailbox.AppKey, "someone@qq.com", false);
        check("row menu: a mailbox off the island has a silent rule", settings.NoticeRule(mailbox.AppKey)?.Level == NoticeLevel.Silent && !NoticeSourceRules.OnIsland(settings, mailbox.AppKey));
        NoticeSourceRules.SetOnIsland(settings, mailbox.AppKey, "someone@qq.com", true);
        check("row menu: back on the island, a mailbox's rule that no longer differs goes", settings.NoticeRule(mailbox.AppKey) is null && NoticeSourceRules.OnIsland(settings, mailbox.AppKey));
        NoticeSourceRules.SetOnIsland(settings, "cli:backup", "backup", false);
        NoticeSourceRules.SetOnIsland(settings, "cli:backup", "backup", true);
        check("row menu: a program's rule stays, as it lists the program", settings.NoticeRule("cli:backup") is { Level: NoticeLevel.Auto, Enabled: true });
    }

    private static void Listing(Action<string, bool> check)
    {
        var settings = new DeckSettings();
        NoticeSourceRules.List(settings, "windows:Some.App", "Some App");
        NoticeSourceRules.List(settings, "windows:Some.App", "Other");
        NoticeSourceRules.List(settings, NoticeKeys.Internal("weather"), "Weather");
        check("row menu: opening an application's settings lists it once with the defaults, and nothing for BrimDeck's own",
            settings.NoticeApps.Count(r => r.Key == "windows:Some.App") == 1 && settings.NoticeRule("windows:Some.App") is { Enabled: true, Level: NoticeLevel.Auto, Name: "Some App" }
            && settings.NoticeRule(NoticeKeys.Internal("weather")) is null);
    }

    private static void Unread(Action<string, bool> check)
    {
        var hub = new NoticeHub();
        var notice = hub.Receive(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = "windows:QQ", AppName = "QQ", InstanceKey = "q1", Title = "群", Body = "消息" }, T0).Notice!;
        hub.MarkViewed(notice.Id);
        int changes = 0, saves = 0; hub.Changed += () => changes++; hub.Persist += _ => saves++;
        hub.MarkUnviewed(notice.Id);
        check("row menu: marked unread, the notice counts as unseen again, once changed and saved", !notice.Viewed && hub.UnviewedCount == 1 && changes == 1 && saves == 1);
        hub.MarkUnviewed(notice.Id);
        check("row menu: marking an unread notice unread changes nothing", changes == 1 && saves == 1);
    }
}
