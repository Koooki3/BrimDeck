using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

// What the notices page offers for a notice (NoticeAgenda): which notices offer times, a code or a to-do, a reminder's own event
// before the times in its words, the past dropped, the times already added, and the titles and words taken. A made-up zone.
internal static class NoticeAgendaTests
{
    private static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone("Test/AgendaChina", TimeSpan.FromHours(8), "Test China", "Test China");
    // 2026-11-22 14:18 in UTC+8, a Sunday, as in the design.
    private static readonly DateTimeOffset Sunday = new(2026, 11, 22, 14, 18, 0, TimeSpan.FromHours(8));
    private static readonly DateTime Now = new(2026, 11, 22, 14, 20, 0);

    private static Notice Made(string title, string body, NoticeTiming? timing = null, bool call = false) => new()
    {
        AppKey = "windows:Outlook", AppName = "Outlook", Title = title, Body = body, CreatedAt = Sunday, ReceivedAt = Sunday, Timing = timing, Call = call
    };

    public static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try { Checks(check); }
        finally { Loc.Use(language); }
    }

    private static void Checks(Action<string, bool> check)
    {
        // Kinds.
        var meeting = Made("周会改到周四下午三点", "王敏：会议室改到 5 楼，请确认能否参加。");
        var read = NoticeAgenda.Read(meeting, China);
        check("Notice agenda: a time in the title is offered", read.Kind == NoticeAgendaKind.Times && read.Times is [{ FromReminder: false } only] && only.Moment.Start == new DateTime(2026, 11, 26, 15, 0, 0));
        check("Notice agenda: a code is offered as a code, with no times",
            NoticeAgenda.Read(Made("GitHub", "你的验证码是 482913，10 分钟内有效"), China) is { Kind: NoticeAgendaKind.Code, Times.Count: 0 });
        check("Notice agenda: plain words can become a to-do", NoticeAgenda.Read(Made("产品群", "小周：好的，更新说明我来写"), China).Kind == NoticeAgendaKind.Text);
        check("Notice agenda: a title alone can become a to-do", NoticeAgenda.Read(Made("记得交周报", ""), China).Kind == NoticeAgendaKind.Text);
        check("Notice agenda: a notice without words offers nothing", NoticeAgenda.Read(Made("", " "), China).Kind == NoticeAgendaKind.None);
        check("Notice agenda: an incoming call offers nothing", NoticeAgenda.Read(Made("王敏", "明天下午三点开会", call: true), China).Kind == NoticeAgendaKind.None);
        foreach (var kind in new[] { NoticeTimeKind.Alarm, NoticeTimeKind.Stopwatch, NoticeTimeKind.Countdown })
            check($"Notice agenda: a {kind} offers nothing", NoticeAgenda.Read(Made("闹钟", "明天下午三点", new NoticeTiming { Kind = kind, StartsAt = Sunday }), China).Kind == NoticeAgendaKind.None);
        check("Notice agenda: an event BrimDeck reminds of itself offers nothing",
            NoticeAgenda.Read(Made("站会", "明天上午十点", new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = Sunday.AddDays(1), Native = true }), China).Kind == NoticeAgendaKind.None);

        // A reminder's own event comes first, in wall time; the same moment in its words is not offered again.
        var reminder = Made("评审会", "周四下午三点 · 3 号会议室", new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero), EndsAt = new DateTimeOffset(2026, 11, 26, 8, 30, 0, TimeSpan.Zero) });
        var reminded = NoticeAgenda.Read(reminder, China);
        check("Notice agenda: a reminder's event is offered first, in local wall time, with its end",
            reminded.Times is [{ FromReminder: true } first] && first.Moment.Start == new DateTime(2026, 11, 26, 15, 0, 0) && first.Moment.End == new DateTime(2026, 11, 26, 16, 30, 0) && !first.Moment.AllDay);
        check("Notice agenda: a reminder says where its time is from", reminded.Times[0].Detail == "来自提醒");
        var other = Made("评审会", "周五上午十点", new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero) });
        check("Notice agenda: a different time in a reminder's words follows its event", NoticeAgenda.Read(other, China).Times is [{ FromReminder: true }, { FromReminder: false } second] && second.Moment.Start == new DateTime(2026, 11, 27, 10, 0, 0));
        var allDay = Made("年假", "", new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = new DateTimeOffset(2026, 11, 25, 16, 0, 0, TimeSpan.Zero), EndsAt = new DateTimeOffset(2026, 11, 27, 16, 0, 0, TimeSpan.Zero) });
        check("Notice agenda: a reminder from midnight to midnight is all day, its end the last day",
            NoticeAgenda.Read(allDay, China).Times is [var whole] && whole.Moment.AllDay && whole.Moment.Start == new DateTime(2026, 11, 26) && whole.Moment.End == new DateTime(2026, 11, 27));
        var oneDay = Made("年假", "", new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = new DateTimeOffset(2026, 11, 25, 16, 0, 0, TimeSpan.Zero), EndsAt = new DateTimeOffset(2026, 11, 26, 16, 0, 0, TimeSpan.Zero) });
        check("Notice agenda: a one-day all-day reminder has no end", NoticeAgenda.Read(oneDay, China).Times is [{ Moment: { AllDay: true, End: null } }]);

        // The past is not offered; with nothing left, the notice is one of words.
        var soon = Made("站会", "今天下午三点开站会");
        var soonRead = NoticeAgenda.Read(soon, China);
        check("Notice agenda: a time later today is open", NoticeAgenda.Open(soonRead, Now).Times.Count == 1);
        check("Notice agenda: a time just begun is still open", NoticeAgenda.Open(soonRead, new DateTime(2026, 11, 22, 15, 9, 0)).Times.Count == 1);
        check("Notice agenda: a time long begun is over, and the notice becomes one of words",
            NoticeAgenda.Open(soonRead, new DateTime(2026, 11, 22, 15, 10, 0)) is { Kind: NoticeAgendaKind.Text, Times.Count: 0 });
        var ranged = new NoticeMoment(new DateTime(2026, 11, 22, 15, 0, 0), new DateTime(2026, 11, 22, 17, 0, 0), false, false, 0, 0, "");
        check("Notice agenda: a time with an end is open until its end", !NoticeAgenda.Over(ranged, new DateTime(2026, 11, 22, 16, 59, 0)) && NoticeAgenda.Over(ranged, new DateTime(2026, 11, 22, 17, 0, 0)));
        var days = new NoticeMoment(new DateTime(2026, 11, 22), new DateTime(2026, 11, 23), true, false, 0, 0, "");
        check("Notice agenda: an all-day time is open through its last day", !NoticeAgenda.Over(days, new DateTime(2026, 11, 23, 23, 59, 0)) && NoticeAgenda.Over(days, new DateTime(2026, 11, 24)));

        // Added.
        var book = new AgendaBook();
        var two = Made("评审时间", "周四下午三点或者周五上午十点");
        var both = NoticeAgenda.Read(two, China).Times;
        check("Notice agenda: two times are both offered", both.Count == 2);
        check("Notice agenda: nothing added, both are open", NoticeAgenda.NotAdded(both, book.FromNotice(two.Id)).Count == 2);
        var added = book.AddEvent(NoticeAgenda.EventText(two, both[0]).Title, both[0].Moment.Start, both[0].Moment.End, both[0].Moment.AllDay, Now, source: AgendaSource.From(two));
        var from = book.FromNotice(two.Id);
        check("Notice agenda: the added time is found by its start", NoticeAgenda.Added(both[0].Moment, from)?.Id == added?.Id && NoticeAgenda.Added(both[1].Moment, from) is null);
        check("Notice agenda: the other time is still offered", NoticeAgenda.NotAdded(both, from) is [var left] && left == both[1]);
        book.UpdateEvent(added!.Id, added.Title, new DateTime(2026, 11, 28, 9, 0, 0), null, false, null);
        check("Notice agenda: an added event moved elsewhere still leaves the other time offered", NoticeAgenda.NotAdded(both, book.FromNotice(two.Id)).Count == 2);
        book.AddTodo("记一下", new DateOnly(2026, 11, 22), Now.AddMinutes(1), source: AgendaSource.From(two));
        check("Notice agenda: as many items as times, every time counts as added", NoticeAgenda.NotAdded(both, book.FromNotice(two.Id)).Count == 0);
        check("Notice agenda: the latest item is the to-do added last", NoticeAgenda.Latest(book.FromNotice(two.Id)) is { Event: null, Todo.Text: "记一下" });
        check("Notice agenda: nothing added has no latest", NoticeAgenda.Latest(book.FromNotice("none")) is { Event: null, Todo: null });

        // Titles and bodies, by the kind of application (NoticeAgenda.EventText).
        check("Notice agenda: another application's title is the event's title and its body the body",
            NoticeAgenda.EventText(meeting, read.Times[0]) == new NoticeEventText("周会改到周四下午三点", "王敏：会议室改到 5 楼，请确认能否参加。", false));
        var untitled = Made("", "周四下午三点开周会");
        check("Notice agenda: without a title another application's words are read as a message",
            NoticeAgenda.EventText(untitled, NoticeAgenda.Read(untitled, China).Times[0]) is { Title: "周四下午三点开周会", Body: null, Confirm: false });
        check("Notice agenda: without words an event takes the application's name", NoticeAgenda.EventText(Made("", ""), read.Times[0]).Title == "Outlook");
        var longTitle = NoticeAgenda.EventText(Made(new string('长', 60), ""), read.Times[0]);
        check("Notice agenda: a long title of another application is cut at forty Chinese characters", longTitle.Title.EndsWith('…') && AgendaStrip.Units(longTitle.Title) <= NoticeAgenda.TitleUnits && !longTitle.Confirm);
        var mail = new Notice { AppKey = "brimdeck:mail", AppName = "邮箱", Origin = NoticeOrigin.Internal, Title = "王敏", Body = "下周二 14:00 版本规划会\n议程：通知识别的进度、计划页的设计稿。",
            CreatedAt = Sunday, ReceivedAt = Sunday, Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail } };
        check("Notice agenda: BrimDeck's mail takes the subject as the title and the preview as the body, the sender left for the source",
            NoticeAgenda.EventText(mail, null) == new NoticeEventText("下周二 14:00 版本规划会", "议程：通知识别的进度、计划页的设计稿。", false) && NoticeAgenda.TodoText(mail) == "下周二 14:00 版本规划会");

        // A chat message: the sentence the time stands in.
        Notice Chat(string body, string app = "QQ") => new() { AppKey = "windows:" + app, AppName = app, Title = "小周", Body = body, CreatedAt = Sunday, ReceivedAt = Sunday };
        NoticeEventText Read(Notice notice) => NoticeAgenda.EventText(notice, NoticeAgenda.Read(notice, China).Times[0]);
        check("Notice agenda: a chat's title is the sentence with the time, the other sentences the body",
            Read(Chat("明天下午 3 点评审会，地点 5 楼大会议室。记得带上上次的反馈记录，重点说竖排的最小宽度。"))
                == new NoticeEventText("明天下午 3 点评审会，地点 5 楼大会议室", "记得带上上次的反馈记录，重点说竖排的最小宽度。", false));
        check("Notice agenda: the thing first and the time last stays one title",
            Read(Chat("下周的评审会大家都要参加，时间定在周四下午三点")) == new NoticeEventText("下周的评审会大家都要参加，时间定在周四下午三点", null, false));
        check("Notice agenda: a time in the middle sentence takes that sentence; the others keep their order",
            Read(Chat("稿子我改完了。周五上午 10 点发给小林确认。确认后我再上传。")) == new NoticeEventText("周五上午 10 点发给小林确认", "稿子我改完了。确认后我再上传。", false));
        check("Notice agenda: a time that is a clause of its own is left out of the title",
            Read(Chat("周六晚上，回家吃饭", "WeChat")) == new NoticeEventText("回家吃饭", null, false));
        check("Notice agenda: an English message is read alike",
            Read(Chat("Can we do lunch tomorrow at noon? I found a new place near the office.", "Teams")) == new NoticeEventText("Can we do lunch tomorrow at noon?", "I found a new place near the office.", false));
        check("Notice agenda: an English sentence whose time is in its middle stays whole",
            Read(Chat("Design review moved to Thursday 3pm, room 5F", "Teams")) == new NoticeEventText("Design review moved to Thursday 3pm, room 5F", null, false));
        var longSentence = Read(Chat("小周：周四下午三点在 5 楼大会议室开评审会，请各位把各自负责部分的修改记录和还没有解决的问题整理好带过来"));
        check("Notice agenda: a sentence longer than forty Chinese characters is offered for the user to confirm", longSentence.Confirm && longSentence.Body is null && longSentence.Title.StartsWith("小周：周四下午三点"));
        check("Notice agenda: a sentence ends at a line's end, and a full stop only before a space",
            NoticeAgenda.Sentence("v1.2 发布在 3 点\n记得看", 9, 3) == new NoticeEventText("v1.2 发布在 3 点", "记得看", false));
        check("Notice agenda: a chat without a time is the title when short, else for the user to choose with the words whole as the body",
            NoticeAgenda.EventText(Chat("好的，更新说明我来写"), null) == new NoticeEventText("好的，更新说明我来写", null, false)
            && NoticeAgenda.Untitled(new string('字', 50)) is { Confirm: true, Body.Length: 50 } long50 && AgendaStrip.Units(long50.Title) <= NoticeAgenda.TitleUnits);
        check("Notice agenda: a chat's to-do takes the message's first line, its spaces collapsed", NoticeAgenda.TodoText(Chat("  小周：好的，   更新说明我来写\n第二行")) == "小周：好的， 更新说明我来写");
        check("Notice agenda: another application's to-do takes the title", NoticeAgenda.TodoText(meeting) == "周会改到周四下午三点");
        check("Notice agenda: a to-do without a body takes the title", NoticeAgenda.TodoText(Made("记得交周报", "")) == "记得交周报");
    }
}
