namespace BrimDeck.Core.Notices;

// What the recent notices page lists: today's notices unless earlier ones were asked for ("查看更早的通知"), only the unseen
// ones under the "未读" filter, earlier days' too (a notice stays unread until the page shows it in the focus, so the filter is
// where an earlier one is found), only one family under the source filter (NoticeFamilies). A search (Query) looks through all
// kept notices, earlier ones too, within the family and "未读"; CodesHidden: hidden codes are searched as the dots the row shows.
public readonly record struct NoticeListFilter(bool Earlier, bool UnreadOnly, NoticeFamily Family = NoticeFamily.All, string Query = "", bool CodesHidden = false)
{
    public IReadOnlyList<string> Terms => NoticeSearch.Terms(Query);
}

// Which notice the recent notices page puts in front as it comes into view, and where its list starts.
// - The panel opened for a notice (the one showing on the island, a planner reminder): that notice, always listed; a filter
//   that would hide it gives way.
// - Otherwise the notice picked last (in the list, or by opening the panel from the island) stays in front from one opening to
//   the next, while the list still shows it. One that only "查看更早的通知", the unread filter, the source filter or the search
//   would bring back gives way to the newest.
public static class NoticePageFocus
{
    // terms: the filter's Terms, when the caller has them already (a list asks once, not once per notice).
    public static bool Listed(Notice notice, NoticeListFilter filter, DateTime today, IReadOnlySet<string> fresh, IReadOnlyList<string>? terms = null)
    {
        terms ??= filter.Terms;
        bool searching = terms.Count > 0;
        return (searching || filter.Earlier || filter.UnreadOnly || notice.ReceivedAt.ToLocalTime().Date == today) && (!filter.UnreadOnly || fresh.Contains(notice.Id))
            && NoticeFamilies.In(notice, filter.Family) && (!searching || NoticeSearch.Matches(notice, terms, filter.CodesHidden));
    }

    // picked: the notice picked last; openedFor: the notice the panel is opening for. Returns the picked notice to keep (null:
    // none, so the newest leads) and the filter the list takes.
    public static (string? Picked, NoticeListFilter Filter) Settle(IReadOnlyList<Notice> notices, string? picked, string? openedFor,
        NoticeListFilter filter, DateTime today, IReadOnlySet<string> fresh)
    {
        if (picked is null || notices.FirstOrDefault(n => n.Id == picked) is not { } notice) return (null, filter);
        if (openedFor == picked)
            return (picked, filter with
            {
                Earlier = filter.Earlier || notice.ReceivedAt.ToLocalTime().Date != today,
                UnreadOnly = filter.UnreadOnly && fresh.Contains(picked),
                Family = NoticeFamilies.In(notice, filter.Family) ? filter.Family : NoticeFamily.All,
                Query = NoticeSearch.Matches(notice, filter.Terms, filter.CodesHidden) ? filter.Query : ""
            });
        return Listed(notice, filter, today, fresh) ? (picked, filter) : (null, filter);
    }

    // The list's scroll offset as the page comes into view, for the selected row at rowTop: the top while the whole row shows
    // above the fade at the list's foot, else the row at the top of the view.
    public static double Offset(double rowTop, double rowHeight, double viewport, double foot)
        => rowTop + rowHeight <= viewport - foot ? 0 : Math.Max(0, rowTop);
}
