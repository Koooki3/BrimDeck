using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// How a coding agent's moments show on the island by its tool's style (AgentShows), how long its hook waits for an approval or
// a question, the styles' clean-up in the settings, and that a file which still holds the old wait time is read.
internal static class AgentShowTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    public static void Run(Action<string, bool> check)
    {
        Moments(check);
        Levels(check);
        Defaults(check);
        Waits(check);
        Keys(check);
        Styles(check);
        Migration(check);
    }

    private static Notice Ask(string harness = "claude", bool questions = false, NoticeCategory? category = null, bool awaited = true) => new()
    {
        AppKey = "cli:Claude Code", AppName = "Claude Code", Title = "t", ReplaceKey = AgentKeys.For(harness, "s1"), Level = NoticeLevel.Persistent,
        Category = category ?? (questions ? NoticeCategory.Info : NoticeCategory.Warning), Awaited = awaited,
        Questions = questions ? [new NoticeQuestion { Id = "0", Question = "q" }] : []
    };

    private static Notice Done(string harness = "claude") => new() { AppKey = "cli:Claude Code", AppName = "Claude Code", Title = "t", ReplaceKey = AgentKeysWire.Done(harness, "s1"), Category = NoticeCategory.Success };
    private static Notice Start(string harness = "claude") => new() { AppKey = "cli:Claude Code", AppName = "Claude Code", Title = "t", ReplaceKey = AgentKeys.Start(harness, "s1"), Category = NoticeCategory.Info };

    private static NoticeShow Show(Notice notice, DeckSettings settings, NoticeAppRule? rule = null)
        => AgentShows.Of(notice, rule, settings, T0, AgentShows.LookOf(notice, settings));

    private static DeckSettings With(Action<AgentStyle> edit, string? forTool = "claude")
    {
        var settings = new DeckSettings();
        var style = new AgentStyle { Id = "mine", Name = "Mine" };
        edit(style);
        settings.AgentStyles = [AgentStyle.Default(), style];
        if (forTool is not null) settings.AgentStyleOf[forTool] = "mine";
        settings.Normalize();
        return settings;
    }

    private static void Moments(Action<string, bool> check)
    {
        check("AgentShows: a finished turn, a start, an approval and a question are told apart by key and content",
            AgentShows.Moment(Done()) == AgentMoment.Done && AgentShows.Moment(Start()) == AgentMoment.Start
            && AgentShows.Moment(Ask()) == AgentMoment.Approval && AgentShows.Moment(Ask(questions: true)) == AgentMoment.Question);
        // AgentAsks.Tell takes the questions away; the hook's category ("info" for a question, "warning" for an approval) stays.
        var toldQuestion = new NoticeMessage { ReplaceId = AgentKeys.For("codeagent", "s"), Category = "info", Wait = true, Holds = true, Questions = [new() { Id = "0", Question = "q" }] };
        var toldApproval = new NoticeMessage { ReplaceId = AgentKeys.For("codex", "s"), Category = "warning", Wait = true, Holds = true };
        AgentAsks.Tell(toldQuestion); AgentAsks.Tell(toldApproval);
        check("AgentShows: a told question stays a question and a told approval an approval",
            AgentShows.Moment(toldQuestion) == AgentMoment.Question && AgentShows.Moment(toldApproval) == AgentMoment.Approval
            && AgentShows.Moment(Ask(category: NoticeCategory.Info, awaited: false)) == AgentMoment.Question);
        check("AgentShows: a notice of no agent has no moment and shows as its level says",
            AgentShows.Moment(new Notice { ReplaceKey = "x" }) is null && AgentShows.LookOf(new Notice { ReplaceKey = "agentx" }, new DeckSettings()) is null);
    }

    private static void Levels(Action<string, bool> check)
    {
        var own = new NoticeStyle { Seconds = 7, Liquid = true, Light = false, Color = "#5DC98C", Sound = "", Icon = false };
        // Every Show × Own for an approval, whose hook asked for level 3.
        foreach (var show in new[] { AgentShow.None, AgentShow.Flash, AgentShow.Stay })
            foreach (var mine in new[] { false, true })
            {
                var settings = With(style => style.Approval = new AgentMomentLook { Show = show, Own = mine, Look = own.Copy(), StaySeconds = 300 });
                settings.NoticeStaySeconds = 45;
                var shown = Show(Ask(), settings);
                var level = show switch { AgentShow.None => NoticeLevel.Silent, AgentShow.Flash => NoticeLevel.Glow, _ => NoticeLevel.Persistent };
                bool styled = mine
                    ? shown.Style.Seconds == 7 && shown.Style.Liquid && !shown.Style.Light && shown.Style.Color == "#5DC98C" && shown.Style.Sound == "" && shown.Style.Icon
                    : ReferenceEquals(shown.Style, settings.NoticeStyles.For(level));
                var stay = TimeSpan.FromSeconds(mine ? 300 : 45);
                var island = show switch { AgentShow.None => TimeSpan.Zero, AgentShow.Flash => TimeSpan.FromSeconds(shown.Style.Seconds), _ => stay };
                check($"AgentShows: an approval with Show {show} and Own {mine} shows at its level, with its look and stay",
                    shown.Level == level && styled && shown.Stay == stay && shown.OnIsland == island
                    && AgentShows.OnIsland(settings.AgentStyleFor("claude").Approval, null, settings) == island);
            }
        // A finished turn asked no level (level 2) and stays when its style says so; a start shows as the style says too.
        var staying = With(style => { style.Done = new() { Show = AgentShow.Stay }; style.Start = new() { Show = AgentShow.Flash }; });
        check("AgentShows: a finished turn and a start show as the style says, whatever the hook asked",
            Show(Done(), staying).Level == NoticeLevel.Persistent && Show(Start(), staying).Level == NoticeLevel.Glow);
        var gone = Ask(); gone.SourcePresent = false;
        check("AgentShows: a staying ask whose session moved on shows once, as every notice with nothing left to handle",
            Show(gone, new DeckSettings()).Level == NoticeLevel.Glow);
        var silenced = new NoticeAppRule { Key = "cli:Claude Code", Level = NoticeLevel.Silent };
        check("AgentShows: an application rule that silences the source keeps its moments off the island",
            Show(Ask(), new DeckSettings(), silenced).Level == NoticeLevel.Silent && Show(Done(), staying, silenced).Level == NoticeLevel.Silent
            && AgentShows.OnIsland(new AgentMomentLook { Show = AgentShow.Stay }, silenced, new DeckSettings()) == TimeSpan.Zero);
        var appLooks = new NoticeAppRule { Key = "cli:Claude Code", Styles = new NoticeLevelStyles { Flash = new() { Seconds = 9 } } };
        check("AgentShows: a moment without a look of its own takes the application's own looks, as every notice does",
            Show(Done(), new DeckSettings(), appLooks).Style.Seconds == 9
            && AgentShows.OnIsland(new AgentMomentLook { Show = AgentShow.Flash }, appLooks, new DeckSettings()) == TimeSpan.FromSeconds(9));
        var waited = Ask(); waited.Timeout = TimeSpan.FromMinutes(30);
        var shortWait = Ask(); shortWait.Timeout = TimeSpan.FromSeconds(12);
        check("AgentShows: the hook's wait does not shorten or lengthen an agent notice's stay on the island",
            Show(waited, new DeckSettings()).Stay == TimeSpan.FromSeconds(60) && Show(shortWait, new DeckSettings()).Stay == TimeSpan.FromSeconds(60));
    }

    // With the default style every moment shows as the island showed it before there were styles.
    private static void Defaults(Action<string, bool> check)
    {
        var settings = new DeckSettings();
        settings.Normalize();
        foreach (var notice in new[] { Done(), Ask(), Ask(questions: true), Ask(awaited: false), Ask(category: NoticeCategory.Info, awaited: false), Start(), Done("unknown-tool"), Ask("unknown-tool") })
        {
            var before = AgentShows.General(notice, null, settings, T0);
            var now = Show(notice, settings);
            // A start was never posted before; with the default style it does not show.
            bool same = notice.ReplaceKey!.StartsWith("agent-start:", StringComparison.Ordinal) ? now.Level == NoticeLevel.Silent
                : now.Level == before.Level && ReferenceEquals(now.Style, before.Style) && now.Stay == before.Stay;
            check($"AgentShows: the default style shows {notice.ReplaceKey} ({notice.Category}) as before", same);
        }
        check("AgentShows: a tool the catalog does not know uses the default style",
            With(_ => { }).AgentStyleFor("hand-made").IsDefault && AgentShows.LookOf(Done("hand-made"), With(style => style.Done = new() { Show = AgentShow.None })) is { Show: AgentShow.Flash });
        check("AgentShows: other notices keep the general rule, the sender's time shortening the stay",
            AgentShows.General(new Notice { Level = NoticeLevel.Persistent, Timeout = TimeSpan.FromSeconds(12) }, null, settings, T0).Stay == TimeSpan.FromSeconds(12)
            && AgentShows.Of(new Notice { Level = NoticeLevel.Persistent, Timeout = TimeSpan.FromSeconds(12) }, null, settings, T0, null).Stay == TimeSpan.FromSeconds(12));
    }

    private static NoticeMessage Asked(string harness, bool holds, bool questions = false) => new()
    {
        Type = NoticeTypes.Notify, ReplaceId = AgentKeys.For(harness, "s"), Wait = true, Holds = holds ? true : null, Category = questions ? "info" : "warning",
        Questions = questions ? [new() { Id = "0", Question = "q", Options = [new() { Key = "0", Label = "a" }] }] : null
    };

    private static void Waits(Action<string, bool> check)
    {
        var settings = new DeckSettings { NoticeStaySeconds = 90 };
        settings.Normalize();
        check("AgentShows.Wait: only an agent's ask that waits is planned",
            AgentShows.Wait(settings, new NoticeMessage { ReplaceId = "x", Wait = true }, null) is null
            && AgentShows.Wait(settings, new NoticeMessage { ReplaceId = AgentKeys.For("codex", "s") }, null) is null
            && AgentShows.Wait(settings, new NoticeMessage { ReplaceId = AgentKeysWire.Done("codex", "s"), Wait = true }, null) is null);
        check("AgentShows.Wait: a holding tool not chosen for the island is only told",
            AgentShows.Wait(settings, Asked("codex", holds: true), null) is { Kind: AgentWaitKind.Tell });
        settings.AgentApprovalsHeld.Add("codex");
        settings.AgentQuestionsHeld.Add("codeagent");
        check("AgentShows.Wait: a holding tool chosen for the island waits as long as the notice stays there",
            AgentShows.Wait(settings, Asked("codex", holds: true), null) == new AgentWait(AgentWaitKind.Island, TimeSpan.FromSeconds(90))
            && AgentShows.Wait(settings, Asked("codeagent", holds: true, questions: true), null) == new AgentWait(AgentWaitKind.Island, TimeSpan.FromSeconds(90)));
        var flashing = With(style => style.Approval = new AgentMomentLook { Show = AgentShow.Flash, Own = true, Look = new NoticeStyle { Seconds = 6 } }, "codex");
        flashing.AgentApprovalsHeld.Add("codex");
        var ownStay = With(style => style.Approval = new AgentMomentLook { Show = AgentShow.Stay, Own = true, StaySeconds = 600 }, "codex");
        ownStay.AgentApprovalsHeld.Add("codex");
        var generalFlash = With(style => style.Approval = new AgentMomentLook { Show = AgentShow.Flash }, "codex");
        generalFlash.AgentApprovalsHeld.Add("codex");
        check("AgentShows.Wait: the wait is the flashing time or the longest stay of the moment's look, general or own",
            AgentShows.Wait(flashing, Asked("codex", true), null) == new AgentWait(AgentWaitKind.Island, TimeSpan.FromSeconds(6))
            && AgentShows.Wait(ownStay, Asked("codex", true), null) == new AgentWait(AgentWaitKind.Island, TimeSpan.FromSeconds(600))
            && AgentShows.Wait(generalFlash, Asked("codex", true), null) == new AgentWait(AgentWaitKind.Island, TimeSpan.FromSeconds(generalFlash.NoticeStyles.Flash.Seconds)));
        var hidden = With(style => style.Approval = new AgentMomentLook { Show = AgentShow.None }, "codex");
        hidden.AgentApprovalsHeld.Add("codex");
        check("AgentShows.Wait: a chosen holding tool whose moment does not show, or whose application is silenced, is only told",
            AgentShows.Wait(hidden, Asked("codex", true), null) is { Kind: AgentWaitKind.Tell }
            && AgentShows.Wait(settings, Asked("codex", true), new NoticeAppRule { Level = NoticeLevel.Silent }) is { Kind: AgentWaitKind.Tell });
        var longest = TimeSpan.FromMilliseconds(NoticeProtocol.MaxTimeoutMs);
        check("AgentShows.Wait: a tool whose prompt shows beside the island waits as long as a sender may, whatever its style",
            AgentShows.Wait(settings, Asked("claude", holds: false), null) == new AgentWait(AgentWaitKind.Long, longest)
            && AgentShows.Wait(settings, Asked("claude", holds: false, questions: true), null) == new AgentWait(AgentWaitKind.Long, longest)
            && AgentShows.Wait(With(style => style.Approval = new AgentMomentLook { Show = AgentShow.None }), Asked("claude", holds: false), null) == new AgentWait(AgentWaitKind.Long, longest));
        check("AgentShows.Wait: a holding tool the catalog does not know waits as long as the notice stays, with the default style",
            AgentShows.Wait(new DeckSettings(), Asked("hand-made", holds: true), null) == new AgentWait(AgentWaitKind.Island, TimeSpan.FromSeconds(new DeckSettings().NoticeStaySeconds)));
    }

    private static void Keys(Action<string, bool> check)
    {
        string start = AgentKeys.Start("codex", "abc:1");
        check("AgentKeys: a start has a key of its own that names its tool and is not an ask",
            start == "agent-start:codex:abc:1" && AgentKeys.Harness(start) == "codex" && AgentKeys.Ask(start) is null && AgentKeys.Started(start) == ("codex", "abc:1")
            && AgentKeys.Done(AgentKeysWire.Done("cursor", "x")) == ("cursor", "x") && AgentKeys.Started(AgentKeys.For("codex", "x")) is null);
    }

    private static void Styles(Action<string, bool> check)
    {
        var look = new AgentMomentLook { Show = (AgentShow)9, StaySeconds = 100, Look = null!, Own = true };
        var style = new AgentStyle { Id = "  a  ", Name = new string('n', 60), Start = null!, Done = null!, Approval = null!, Question = look };
        var styles = AgentStyle.Normalize([null!, style, new AgentStyle { Id = "a" }, new AgentStyle { Id = "" }, new AgentStyle { Id = AgentStyle.DefaultId, Name = "x" }]);
        check("AgentStyle.Normalize: the default first, one style per id, blank ids dropped",
            styles.Count == 2 && styles[0].IsDefault && styles[1].Id == "a" && styles[1].Name.Length == AgentStyle.MaxName);
        check("AgentStyle.Normalize: missing moments take the defaults, an unknown show is none, a stay snaps to a step and an own look shows its icon",
            styles[1].Start.Show == AgentShow.None && styles[1].Done.Show == AgentShow.Flash && styles[1].Approval.Show == AgentShow.Stay
            && look.Show == AgentShow.None && look.StaySeconds == 120 && look.Look is { Icon: true });
        check("AgentStyle.Normalize: no styles at all is the default alone", AgentStyle.Normalize(null) is [{ IsDefault: true }]);
        var settings = new DeckSettings
        {
            AgentStyles = [new AgentStyle { Id = "b" }],
            AgentStyleOf = new() { ["codex"] = "b", ["cursor"] = AgentStyle.DefaultId, ["kimi"] = "missing", [""] = "b" }
        };
        settings.Normalize();
        check("DeckSettings.Normalize: a tool keeps a style that exists and is not the default",
            settings.AgentStyles[0].IsDefault && settings.AgentStyleOf.Count == 1 && settings.AgentStyleOf["codex"] == "b"
            && settings.AgentStyleFor("codex").Id == "b" && settings.AgentStyleFor("kimi").IsDefault && settings.AgentStyleFor(null).IsDefault);
        var copy = settings.Copy();
        copy.AgentStyles[1].Done.Show = AgentShow.None;
        check("DeckSettings.Copy: the styles are copied, not shared", settings.AgentStyles[1].Done.Show == AgentShow.Flash);
    }

    private static void Migration(Action<string, bool> check)
    {
        // The setting is gone without a migration step: a file that still holds it is read as any file with an unknown member.
        var old = SettingsMigrations.Parse("""{"AppVersion":"1.3.3","AgentWaitMinutes":10,"NoticeStaySeconds":90}""");
        var read = SettingsMigrations.Read(old, new Version(1, 3, 3), out _);
        check("DeckSettings: a file that still holds the agents' wait time is read, and the time is no setting any more",
            read.NoticeStaySeconds == 90 && typeof(DeckSettings).GetProperty("AgentWaitMinutes") is null && !Profiles.GlobalKeys.Contains("AgentWaitMinutes"));
    }
}
