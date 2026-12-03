using BrimDeck.Core.Notices;

// Which notice the recent notices page puts in front as it comes into view, and what its list holds (NoticePageFocus).
internal static class NoticePageFocusTests
{
    public static void Run(Action<string, bool> check)
    {
        var today = DateTime.Today;
        Notice At(string id, DateTime local) => new() { Id = id, ReceivedAt = new DateTimeOffset(local) };
        var newest = At("newest", today.AddHours(12));
        var picked = At("picked", today.AddHours(9));
        var old = At("old", today.AddDays(-1).AddHours(12));
        Notice[] notices = [newest, picked, old];
        var all = new NoticeListFilter(false);
        var none = new HashSet<string>();
        // The rows as the list has them: one per notice, in order; deep: the picked notice's row lies past the first page.
        int Row(Notice notice) => Array.IndexOf(notices, notice);
        int Deep(Notice notice) => notice.Id == "picked" ? NoticePageFocus.PageRows : Row(notice);

        var kept = NoticePageFocus.Settle(notices, "picked", null, all, none, Row);
        check("page focus: the notice picked last stays in front while its row is on the first page", kept.Picked == "picked" && kept.Filter == all);

        var earlier = NoticePageFocus.Settle(notices, "old", null, all, none, Row);
        check("page focus: a picked notice of an earlier day stays in front too", earlier.Picked == "old" && earlier.Filter == all);

        var deep = NoticePageFocus.Settle(notices, "picked", null, all, none, Deep);
        check("page focus: a picked notice past the first page gives way to the newest", deep.Picked is null && deep.Filter == all);

        var unread = new NoticeListFilter(true);
        var read = NoticePageFocus.Settle(notices, "picked", null, unread, new HashSet<string> { "newest" }, Row);
        check("page focus: a picked notice the unread filter hides gives way to the newest", read.Picked is null && read.Filter == unread);

        var gone = NoticePageFocus.Settle(notices, "deleted", null, all, none, Row);
        check("page focus: a picked notice that is gone leaves nothing picked", gone.Picked is null);
        check("page focus: nothing picked stays so", NoticePageFocus.Settle(notices, null, null, all, none, Row).Picked is null);

        var opened = NoticePageFocus.Settle(notices, "newest", "newest", unread, new HashSet<string> { "newest" }, Row);
        check("page focus: the notice opened from the island is in front and the filter keeps it", opened.Picked == "newest" && opened.Filter == unread);
        var openedRead = NoticePageFocus.Settle(notices, "picked", "picked", unread, none, Row);
        check("page focus: the unread filter gives way to the notice the panel opened for", openedRead.Picked == "picked" && openedRead.Filter == all);
        var openedDeep = NoticePageFocus.Settle(notices, "picked", "picked", all, none, Deep);
        check("page focus: the notice the panel opened for stays in front however far down its row is", openedDeep.Picked == "picked");

        check("page focus: the list lists the notices of every day", NoticePageFocus.Listed(newest, all, none) && NoticePageFocus.Listed(old, all, none));
        check("page focus: the unread filter lists an earlier day's unread notice, and no read one",
            NoticePageFocus.Listed(old, unread, new HashSet<string> { "old" }) && !NoticePageFocus.Listed(old, unread, none));

        check("page focus: a row whole above the fade keeps the list at its top", NoticePageFocus.Offset(100, 50, 200, 24) == 0);
        check("page focus: a row reaching into the fade moves to the top of the view", NoticePageFocus.Offset(140, 50, 200, 24) == 140);
        check("page focus: a row below the view moves to the top of the view", NoticePageFocus.Offset(600, 50, 200, 24) == 600);
    }
}
