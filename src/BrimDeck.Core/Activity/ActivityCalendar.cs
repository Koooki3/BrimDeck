using System.Globalization;

namespace BrimDeck.Core.Activity;

public sealed record ActivityCalendarCell(int Column, int Row, DateOnly Date, bool InRange, bool IsFuture, bool IsToday);
public sealed record ActivityMonthLabel(int Column, string Text, int Year, int Month);

public sealed record ActivityCalendarGrid(
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly GridOrigin,
    DayOfWeek WeekStart,
    int Columns,
    IReadOnlyList<ActivityCalendarCell> Cells,
    IReadOnlyList<ActivityMonthLabel> MonthLabels)
{
    public const int Rows = 7;

    public ActivityCalendarCell? CellAt(int column, int row)
    {
        if (column < 0 || column >= Columns || row < 0 || row >= Rows) return null;
        int idx = column * Rows + row;
        return idx >= 0 && idx < Cells.Count ? Cells[idx] : null;
    }

    public (int Column, int Row)? CoordOf(DateOnly date)
    {
        if (date < StartDate || date > EndDate) return null;
        int offset = date.DayNumber - GridOrigin.DayNumber;
        if (offset < 0) return null;
        int col = offset / Rows;
        int row = offset % Rows;
        return col >= 0 && col < Columns ? (col, row) : null;
    }

    public DateOnly? DateAt(int column, int row)
        => CellAt(column, row) is { InRange: true } cell ? cell.Date : null;
}

// Pure bijective calendar layout engine (A13: never hardcodes 52/53 columns; handles leap days and 54-column spans).
public static class ActivityCalendar
{
    public static (DateOnly Start, DateOnly End) ResolveRange(
        ActivityRangePreset preset, DateOnly today, int calendarYear, DateOnly? customStart, DateOnly? customEnd)
    {
        return preset switch
        {
            ActivityRangePreset.Days30 => (today.AddDays(-29), today),
            ActivityRangePreset.Days90 => (today.AddDays(-89), today),
            ActivityRangePreset.Days365 => (today.AddDays(-364), today),
            ActivityRangePreset.CalendarYear => ResolveYear(calendarYear, today),
            ActivityRangePreset.Custom => ResolveCustom(customStart, customEnd, today),
            _ => (today.AddDays(-364), today)
        };
    }

    private static (DateOnly Start, DateOnly End) ResolveYear(int year, DateOnly today)
    {
        int clamped = Math.Clamp(year == 0 ? today.Year : year, 2008, today.Year);
        var start = new DateOnly(clamped, 1, 1);
        var end = new DateOnly(clamped, 12, 31);
        return (start, end);
    }

    private static (DateOnly Start, DateOnly End) ResolveCustom(DateOnly? start, DateOnly? end, DateOnly today)
    {
        var e = end ?? today;
        var s = start ?? e.AddDays(-364);
        if (e < s) (s, e) = (e, s);
        if (e.DayNumber - s.DayNumber > 366) s = e.AddDays(-366);
        return (s, e);
    }

    public static ActivityCalendarGrid BuildGrid(DateOnly startDate, DateOnly endDate, DayOfWeek weekStart, DateOnly today)
    {
        if (endDate < startDate) (startDate, endDate) = (endDate, startDate);

        int leadOffset = ((int)startDate.DayOfWeek - (int)weekStart + 7) % 7;
        var gridOrigin = startDate.AddDays(-leadOffset);
        int totalSlots = endDate.DayNumber - gridOrigin.DayNumber + 1;
        int columns = (totalSlots + 6) / 7;

        var cells = new List<ActivityCalendarCell>(columns * 7);
        var monthLabels = new List<ActivityMonthLabel>(14);
        int lastMonth = -1;
        int lastYear = -1;
        int lastLabelCol = -10;

        for (int col = 0; col < columns; col++)
        {
            bool monthPlacedInCol = false;
            for (int row = 0; row < 7; row++)
            {
                var date = gridOrigin.AddDays(col * 7 + row);
                bool inRange = date >= startDate && date <= endDate;
                bool isFuture = date > today;
                bool isToday = date == today;
                cells.Add(new ActivityCalendarCell(col, row, date, inRange, isFuture, isToday));

                if (inRange && !monthPlacedInCol && (date.Month != lastMonth || date.Year != lastYear))
                {
                    // Place label on the column containing the 1st of the month (or the very first in-range column)
                    if (date == startDate || date.Day == 1)
                    {
                        if (col - lastLabelCol >= 2)
                        {
                            monthLabels.Add(new ActivityMonthLabel(col, MonthText(date), date.Year, date.Month));
                            lastLabelCol = col;
                        }
                        lastMonth = date.Month;
                        lastYear = date.Year;
                        monthPlacedInCol = true;
                    }
                }
            }
        }

        return new ActivityCalendarGrid(startDate, endDate, gridOrigin, weekStart, columns, cells, monthLabels);
    }

    public static string MonthText(DateOnly date)
    {
        if (Loc.IsEnglish)
            return date.ToString("MMM", CultureInfo.InvariantCulture);
        return $"{date.Month}月";
    }

    public static string WeekdayShort(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Loc.T("一", "Mon"),
        DayOfWeek.Tuesday => Loc.T("二", "Tue"),
        DayOfWeek.Wednesday => Loc.T("三", "Wed"),
        DayOfWeek.Thursday => Loc.T("四", "Thu"),
        DayOfWeek.Friday => Loc.T("五", "Fri"),
        DayOfWeek.Saturday => Loc.T("六", "Sat"),
        DayOfWeek.Sunday => Loc.T("日", "Sun"),
        _ => ""
    };

    public static DayOfWeek RowWeekday(DayOfWeek weekStart, int row) => (DayOfWeek)(((int)weekStart + row) % 7);

    // DST-safe conversion from DateTimeOffset instant to local or UTC DateOnly (H3).
    public static DateOnly InstantToDate(DateTimeOffset instant, DateAxisKind axis, TimeZoneInfo? localZone = null)
    {
        if (axis == DateAxisKind.UtcCalendar)
            return DateOnly.FromDateTime(instant.UtcDateTime);
        var tz = localZone ?? TimeZoneInfo.Local;
        var converted = TimeZoneInfo.ConvertTime(instant, tz);
        return DateOnly.FromDateTime(converted.DateTime);
    }

    public static DateOnly TodayFor(DateAxisKind axis, DateTimeOffset now, TimeZoneInfo? localZone = null)
        => InstantToDate(now, axis, localZone);
}
