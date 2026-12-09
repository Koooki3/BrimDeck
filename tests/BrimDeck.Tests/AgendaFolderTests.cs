using System.Globalization;
using System.Text;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

// The planner's folder (dev-docs/planner-storage.md): items as iCalendar files and back unchanged, what other programs wrote kept
// through an edit, times of other zones, agenda.json moved into the folder, the index, and changes from both sides.
static class AgendaFolderTests
{
    private static DateTime T(string text) => DateTime.ParseExact(text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    private static DateOnly D(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly DateTime Now = T("2026-12-09 10:30");
    private static readonly DateTime UtcNow = T("2026-12-09 02:30");
    private static readonly TimeZoneInfo China = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
    private static readonly TimeZoneInfo Pacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");

    public static void Run(string root, Action<string, bool> check)
    {
        string language = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            RoundTrip(check);
            Lines(check);
            Others(check);
            Folder(Path.Combine(root, "agenda-folder"), check);
            BothSides(Path.Combine(root, "agenda-sides"), check);
        }
        finally { Loc.Use(language); }
    }

    private static string Json(AgendaEvent item) => AgendaStore.Node(item).ToJsonString();
    private static string Json(AgendaTodo item) => AgendaStore.Node(item).ToJsonString();
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static AgendaBook Sample()
    {
        var book = new AgendaBook();
        var source = new AgendaSource { NoticeId = "n1", AppKey = "windows:Outlook", AppName = "Outlook", Sender = "王敏", Icon = "app:outlook" };
        book.AddEvent("出差上海，见客户；带样品", T("2026-11-23 20:00"), T("2026-11-25 12:00"), false, Now, "第一行\n第二行 \\ 反斜杠, 逗号; 分号", source, remind: 15);
        book.AddEvent("小周生日", T("2026-11-24 00:00"), T("2026-11-24 00:00"), true, Now, remind: -540);
        book.AddEvent("跨天全天", T("2026-12-01 00:00"), T("2026-12-03 00:00"), true, Now, remind: 900);
        var daily = book.AddEvent("站会", T("2026-11-23 09:30"), T("2026-11-23 09:45"), false, Now, repeat: AgendaRepeat.Daily, remind: 0)!;
        book.SkipOccurrence(daily.Id, D("2026-11-25"));
        book.EndBefore(daily.Id, D("2026-12-20"));
        book.AddEvent("周报", T("2026-11-23 17:00"), T("2026-11-23 18:00"), false, Now, repeat: AgendaRepeat.Weekdays);
        book.AddEvent("例会", T("2026-11-24 14:00"), T("2026-11-24 15:00"), false, Now, repeat: AgendaRepeat.Weekly);
        var monthly = book.AddEvent("房租", T("2026-01-31 00:00"), null, true, Now, repeat: AgendaRepeat.Monthly)!;
        book.SkipOccurrence(monthly.Id, D("2026-03-31"));
        book.AddEvent("纪念日", T("2024-02-29 00:00"), null, true, Now, repeat: AgendaRepeat.Yearly);
        book.AddEvent("这是一个非常非常长的中文标题，用来检查超过七十五个字节时的折行不会把一个汉字的字节拆开，再多写几个字", T("2026-11-26 10:00"), T("2026-11-26 11:00"), false, Now);
        book.AddTodo("整理宣传视频素材", D("2026-11-30"), Now);
        book.AddTodo("长期待办", null, Now, source);
        book.SetDone(book.AddTodo("订会议室", D("2026-11-22"), Now)!.Id, true, T("2026-11-22 09:15").AddSeconds(7));
        book.Restore(new AgendaTodo { Id = "old", Text = "旧版本的待办", Day = D("2026-11-20") });
        book.SetNote(D("2026-11-22"), "第一行\n第二行 \"引号\"");
        return book;
    }

    private static void RoundTrip(Action<string, bool> check)
    {
        var book = Sample();
        bool events = true, todos = true;
        foreach (var zone in new[] { China, Pacific })
        {
            foreach (var item in book.Events)
            {
                var read = AgendaIcsItems.Read(Bytes(AgendaIcsItems.Write(AgendaFileItem.Of(item, 7), null, zone, UtcNow)), zone, "x");
                events &= read is { Kind: AgendaFileKind.Event, Order: 7 } && Json(read.Event!) == Json(item);
            }
            foreach (var item in book.Todos)
            {
                var read = AgendaIcsItems.Read(Bytes(AgendaIcsItems.Write(AgendaFileItem.Of(item, 3), null, zone, UtcNow)), zone, "x");
                todos &= read is { Kind: AgendaFileKind.Todo } && Json(read.Todo!) == Json(item);
            }
        }
        var note = AgendaIcsItems.Read(Bytes(AgendaIcsItems.Write(AgendaFileItem.Of(D("2026-11-22"), "第一行\n第二行"), null, China, UtcNow)), China, "x");
        check("Agenda iCalendar: every event and to-do kind round-trips exactly through its own file, in two time zones",
            events && todos && note is { Kind: AgendaFileKind.Note, Note: "第一行\n第二行" } && note.Day == D("2026-11-22"));

        var weekdays = AgendaIcsItems.Write(AgendaFileItem.Of(book.Events.Single(e => e.Title == "周报")), null, China, UtcNow);
        var daily = AgendaIcsItems.Write(AgendaFileItem.Of(book.Events.Single(e => e.Title == "站会")), null, China, UtcNow);
        var allDay = AgendaIcsItems.Write(AgendaFileItem.Of(book.Events.Single(e => e.Title == "跨天全天")), null, China, UtcNow);
        var done = AgendaIcsItems.Write(AgendaFileItem.Of(book.Todos.Single(t => t.Text == "订会议室")), null, China, UtcNow);
        check("Agenda iCalendar: standard properties (RRULE, UNTIL, EXDATE, exclusive all-day DTEND, VALARM, UTC COMPLETED)",
            weekdays.Contains("RRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR\r\n") && daily.Contains("RRULE:FREQ=DAILY;UNTIL=20261219T235959\r\n")
            && daily.Contains("EXDATE:20261125T093000\r\n") && daily.Contains("TRIGGER:PT0M\r\n") && daily.Contains("DTSTART:20261123T093000\r\n")
            && allDay.Contains("DTSTART;VALUE=DATE:20261201\r\n") && allDay.Contains("DTEND;VALUE=DATE:20261204\r\n") && allDay.Contains("TRIGGER:-PT900M\r\n")
            && done.Contains("STATUS:COMPLETED\r\n") && done.Contains("COMPLETED:20261122T011507Z\r\n") && done.Contains("X-BRIMDECK-DONE:2026-11-22T09:15:07\r\n")
            && done.Contains("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n") && done.Contains("UID:"));

        var export = AgendaIcsItems.Export(book.Snapshot(), China, UtcNow);
        var back = AgendaIcsItems.Import(Bytes(export), China);
        check("Agenda iCalendar: export of everything in one file imports back the same events, to-dos and notes",
            back.Events.Select(Json).SequenceEqual(book.Events.Select(Json)) && back.Todos.Select(Json).SequenceEqual(book.Todos.Select(Json))
            && back.Notes.Count == 1 && back.Notes[D("2026-11-22")] == book.Note(D("2026-11-22")));
    }

    private static void Lines(Action<string, bool> check)
    {
        var book = Sample();
        var text = AgendaIcsItems.Write(AgendaFileItem.Of(book.Events.Single(e => e.Title.StartsWith("这是一个"))), null, China, UtcNow);
        var lines = text.Split("\r\n");
        bool folded = lines.Length > 3 && lines.All(line => Encoding.UTF8.GetByteCount(line) <= 75) && !text.Replace("\r\n", "").Contains('\n')
            && text.Contains("\r\n ") && !text.Contains('�');

        // A fold some other program made in the middle of a character's bytes: unfolded before decoding.
        var title = Encoding.UTF8.GetBytes("SUMMARY:中文标题");
        int cut = Encoding.UTF8.GetByteCount("SUMMARY:中") + 1;
        var raw = new List<byte>(Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:a\r\nDTSTART:20261201T100000\r\n"));
        raw.AddRange(title[..cut]); raw.AddRange("\r\n "u8.ToArray()); raw.AddRange(title[cut..]);
        raw.AddRange(Encoding.UTF8.GetBytes("\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n"));
        var split = AgendaIcsItems.Read(raw.ToArray(), China, "x");
        check("Agenda iCalendar: lines fold at 75 octets without splitting characters, and folds inside a character are undone",
            folded && split?.Event?.Title == "中文标题");
    }

    private const string OtherEvent = """
        BEGIN:VCALENDAR
        VERSION:2.0
        PRODID:-//Other//Calendar//EN
        BEGIN:VTIMEZONE
        TZID:America/New_York
        END:VTIMEZONE
        BEGIN:VEVENT
        UID:other-1@example.com
        DTSTAMP:20261201T000000Z
        DTSTART;TZID=America/New_York:20261210T090000
        DTEND;TZID=America/New_York:20261210T100000
        RRULE:FREQ=WEEKLY;INTERVAL=2
        SUMMARY:双周会
        LOCATION:三楼会议室
        X-OTHER-APP:keep me
        ATTENDEE;CN="Wang, Min":mailto:wm@example.com
        BEGIN:VALARM
        ACTION:DISPLAY
        DESCRIPTION:Reminder
        TRIGGER:-PT10M
        END:VALARM
        BEGIN:VALARM
        ACTION:AUDIO
        TRIGGER;RELATED=END:PT5M
        END:VALARM
        END:VEVENT
        BEGIN:VEVENT
        UID:other-1@example.com
        RECURRENCE-ID;TZID=America/New_York:20261224T090000
        DTSTART;TZID=America/New_York:20261224T130000
        DTEND;TZID=America/New_York:20261224T140000
        SUMMARY:双周会（改到下午）
        END:VEVENT
        END:VCALENDAR
        """;

    private static void Others(Action<string, bool> check)
    {
        var bytes = Bytes(OtherEvent.Replace("\n", "\r\n"));
        var read = AgendaIcsItems.Read(bytes, China, "file")!.Event!;
        // 09:00 in New York on 10 December is 22:00 in China; an every-other-week rule the planner cannot say shows once.
        bool understood = read is { Id: "other-1@example.com", Title: "双周会", Repeat: AgendaRepeat.None, Remind: 10, AllDay: false }
            && read.Start == T("2026-12-10 22:00") && read.End == T("2026-12-10 23:00");

        var edited = AgendaBook.Shape(read.Id, "双周例会", read.Start.AddHours(1), read.End.AddHours(1), false, "加了正文", null, read.Created, remind: 30)!;
        var written = AgendaIcsItems.Write(AgendaFileItem.Of(edited), bytes, China, UtcNow);
        var again = AgendaIcsItems.Read(Bytes(written), China, "file")!.Event!;
        bool kept = written.Contains("RRULE:FREQ=WEEKLY;INTERVAL=2\r\n") && written.Contains("LOCATION:三楼会议室\r\n") && written.Contains("X-OTHER-APP:keep me\r\n")
            && written.Contains("ATTENDEE;CN=\"Wang, Min\":mailto:wm@example.com\r\n") && written.Contains("TRIGGER;RELATED=END:PT5M\r\n")
            && written.Contains("RECURRENCE-ID;TZID=America/New_York:20261224T090000\r\n") && written.Contains("SUMMARY:双周会（改到下午）\r\n")
            && written.Contains("DTSTART;TZID=America/New_York:20261210T100000\r\n") && written.Contains("TRIGGER:-PT30M\r\n")
            && written.Contains("PRODID:-//Other//Calendar//EN\r\n") && !written.Contains("TRIGGER:-PT10M")
            && again is { Title: "双周例会", Detail: "加了正文", Remind: 30 } && again.Start == T("2026-12-10 23:00");

        const string utc = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:u\r\nDTSTART:20261201T010000Z\r\nDURATION:PT90M\r\nRRULE:FREQ=DAILY;COUNT=3\r\nEXDATE:20261202T010000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var counted = AgendaIcsItems.Read(Bytes(utc), China, "f")!.Event!;
        const string allDay = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:d\r\nDTSTART;VALUE=DATE:20261205\r\nSUMMARY:无结束的全天\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var single = AgendaIcsItems.Read(Bytes(allDay), China, "f")!.Event!;
        const string todo = "BEGIN:VCALENDAR\r\nBEGIN:VTODO\r\nUID:t\r\nSUMMARY:别处的待办\r\nDUE;VALUE=DATE:20261212\r\nSTATUS:IN-PROCESS\r\nPRIORITY:1\r\nEND:VTODO\r\nEND:VCALENDAR\r\n";
        var task = AgendaIcsItems.Read(Bytes(todo), China, "f")!.Todo!;
        var ticked = AgendaIcsItems.Write(AgendaFileItem.Of(task with { Done = true, DoneAt = T("2026-12-09 08:00") }), Bytes(todo), China, UtcNow);
        var renamed = AgendaIcsItems.Write(AgendaFileItem.Of(task with { Text = "改名" }), Bytes(todo), China, UtcNow);
        check("Agenda iCalendar: other programs' items read in local time, and edits keep everything the planner does not show",
            understood && kept
            && counted is { Title: "（无标题）", Repeat: AgendaRepeat.Daily } && counted.Start == T("2026-12-01 09:00") && counted.End == T("2026-12-01 10:30")
            && counted.Until == D("2026-12-03") && counted.Skipped.SequenceEqual([D("2026-12-02")])
            && single is { AllDay: true } && single.FirstDay == D("2026-12-05") && single.LastDay == D("2026-12-05")
            && task is { Text: "别处的待办", Done: false } && task.Day == D("2026-12-12")
            && ticked.Contains("STATUS:COMPLETED\r\n") && ticked.Contains("PRIORITY:1\r\n") && ticked.Contains("COMPLETED:20261209T000000Z\r\n")
            && renamed.Contains("STATUS:IN-PROCESS\r\n") && renamed.Contains("SUMMARY:改名\r\n"));

        bool refused;
        try { AgendaIcsItems.Read(Bytes("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:a\r\nDTSTART:20261201T010000Z\r\nEND:VEVENT\r\nBEGIN:VEVENT\r\nUID:b\r\nDTSTART:20261201T010000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n"), China, "f"); refused = false; }
        catch (FormatException) { refused = true; }
        bool broken;
        try { AgendaIcsItems.Read(Bytes("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:a\r\n"), China, "f"); broken = false; }
        catch (FormatException) { broken = true; }
        check("Agenda iCalendar: a file of two items or of unclosed components is refused as unreadable", refused && broken);
    }

    private static void Folder(string folder, Action<string, bool> check)
    {
        Directory.CreateDirectory(folder);
        var book = Sample();
        book.RemindedTo = T("2026-12-09 10:00");
        new AgendaStore(folder).Write(book.Snapshot());
        var store = new AgendaFolder(folder);
        var read = store.Open(Now, China, UtcNow);
        var ledger = new AgendaLedger();
        var data = ledger.Load(read);
        bool migrated = read.State == AgendaReadState.Loaded && !File.Exists(Path.Combine(folder, "agenda.json"))
            && Directory.GetFiles(folder, "agenda.migrated-20261209-103000.json").Length == 1
            && AgendaStore.Serialize(data) == AgendaStore.Serialize(book.Snapshot())
            && File.Exists(Path.Combine(store.RootPath, "events", "displayname")) && File.Exists(Path.Combine(store.RootPath, ".brimdeck", "state.json"))
            && Directory.GetFiles(Path.Combine(store.RootPath, "events"), "*.ics").Length == book.Events.Count
            && Directory.GetFiles(Path.Combine(store.RootPath, "todos"), "*.ics").Length == book.Todos.Count
            && Directory.GetFiles(Path.Combine(store.RootPath, "notes"), "*.ics").Length == 1;
        check("Agenda folder: agenda.json moves into one iCalendar file an item, and reads back to the same planner data in the same order",
            migrated && read.IndexStale);

        store.WriteIndex(ledger.Index(), China);
        var second = new AgendaFolder(folder).Open(Now, China, UtcNow);
        var fromIndex = new AgendaLedger().Load(second);
        check("Agenda folder: the index gives the same data at the next start without reading the files again",
            !second.IndexStale && AgendaStore.Serialize(fromIndex) == AgendaStore.Serialize(data));
    }

    private static void BothSides(string folder, Action<string, bool> check)
    {
        Directory.CreateDirectory(folder);
        var store = new AgendaFolder(folder);
        var ledger = new AgendaLedger();
        var book = new AgendaBook(ledger.Load(store.Open(Now, China, UtcNow)));
        var first = book.AddEvent("一", T("2026-12-10 09:00"), T("2026-12-10 10:00"), false, Now)!;
        var second = book.AddEvent("二", T("2026-12-11 09:00"), T("2026-12-11 10:00"), false, Now)!;
        book.SetNote(D("2026-12-10"), "便签");
        var (ops, state) = ledger.Plan(book.Snapshot());
        ledger.Done(ops, store.Apply(ops, state, China, UtcNow));
        bool quiet = store.Scan(China) is { Changed.Count: 0, Removed.Count: 0 };

        book.UpdateEvent(first.Id, "一（改）", first.Start, first.End, false, null);
        var (one, _) = ledger.Plan(book.Snapshot());
        ledger.Done(one, store.Apply(one, null, China, UtcNow));
        bool onlyChanged = one.Count == 1 && one[0].Path == "events/" + first.Id + ".ics" && ledger.Plan(book.Snapshot()).Ops.Count == 0;

        // Another program: changes the second event, adds a calendar of its own with an event and a note for the same day, removes
        // the first event's file, and leaves a broken file.
        var secondPath = Path.Combine(store.RootPath, "events", second.Id + ".ics");
        File.WriteAllText(secondPath, File.ReadAllText(secondPath).Replace("SUMMARY:二", "SUMMARY:二（手机上改）"));
        Directory.CreateDirectory(Path.Combine(store.RootPath, "work"));
        File.WriteAllText(Path.Combine(store.RootPath, "work", "abc.ics"), "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:abc\r\nDTSTART:20261212T010000Z\r\nSUMMARY:工作日历\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        File.WriteAllText(Path.Combine(store.RootPath, "work", "note.ics"), "BEGIN:VCALENDAR\r\nBEGIN:VJOURNAL\r\nUID:j\r\nDTSTART;VALUE=DATE:20261210\r\nDESCRIPTION:手机便签\r\nEND:VJOURNAL\r\nEND:VCALENDAR\r\n");
        File.WriteAllText(Path.Combine(store.RootPath, "work", "bad.ics"), "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\n");
        File.Delete(Path.Combine(store.RootPath, "events", first.Id + ".ics"));
        var scan = store.Scan(China);
        ledger.Merge(scan, book);
        bool merged = book.FindEvent(second.Id)?.Title == "二（手机上改）" && book.FindEvent("abc")?.Title == "工作日历" && book.FindEvent(first.Id) is null
            && book.Note(D("2026-12-10")) == "便签\n\n手机便签" && ledger.Unreadable == 1 && !ledger.IsOwn("abc") && ledger.IsOwn(second.Id)
            && ledger.Plan(book.Snapshot()).Ops.Count == 0 && File.Exists(Path.Combine(store.RootPath, "work", "bad.ics"));

        // Changed here and not written yet, and changed there meanwhile: this side's change is kept and written over the file.
        book.UpdateEvent(second.Id, "二（电脑上改）", second.Start, second.End, false, null);
        File.WriteAllText(secondPath, File.ReadAllText(secondPath).Replace("SUMMARY:二（手机上改）", "SUMMARY:二（手机上又改）"));
        ledger.Merge(store.Scan(China), book);
        var (mine, _) = ledger.Plan(book.Snapshot());
        ledger.Done(mine, store.Apply(mine, null, China, UtcNow));
        bool localWins = book.FindEvent(second.Id)?.Title == "二（电脑上改）" && File.ReadAllText(secondPath).Contains("SUMMARY:二（电脑上改）");

        // A note edited where two files had it: written to the first, the other removed.
        book.SetNote(D("2026-12-10"), "合并后的便签");
        var (notes, _) = ledger.Plan(book.Snapshot());
        ledger.Done(notes, store.Apply(notes, null, China, UtcNow));
        bool noteOps = notes.Count == 2 && notes.Count(op => op.Item is null) == 1 && !File.Exists(Path.Combine(store.RootPath, "work", "note.ics"));

        // Not written to a file that a write is still waiting on: a scan taken before the write is left out.
        book.UpdateEvent(second.Id, "三", second.Start, second.End, false, null);
        var early = store.Scan(China);
        var (late, _) = ledger.Plan(book.Snapshot());
        File.WriteAllText(secondPath, File.ReadAllText(secondPath).Replace("SUMMARY:二（电脑上改）", "SUMMARY:别处"));
        var stale = store.Scan(China);
        ledger.Merge(stale, book);
        ledger.Done(late, store.Apply(late, null, China, UtcNow));
        ledger.Merge(early, book);
        bool busy = book.FindEvent(second.Id)?.Title == "三" && File.ReadAllText(secondPath).Contains("SUMMARY:三");

        // The folder removed by hand: everything is written again.
        Directory.Delete(store.RootPath, true);
        var missing = store.Scan(China);
        if (missing.Missing) ledger.Forget();
        var (all, allState) = ledger.Plan(book.Snapshot());
        ledger.Done(all, store.Apply(all, allState, China, UtcNow));
        var reread = new AgendaLedger().Load(new AgendaFolder(folder).Open(Now, China, UtcNow));
        bool rewritten = missing.Missing && reread.Events.Count == book.Events.Count && reread.Notes[D("2026-12-10")] == "合并后的便签";

        check("Agenda folder: own writes are not read back, only changed files are written, other programs' changes join, local changes win",
            quiet && onlyChanged && merged && localWins && noteOps && busy && rewritten);
    }
}
