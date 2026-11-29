using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// How a notice shows on the island: its level, its look, and how long it stays at most while it stays until handled.
public sealed record NoticeShow(NoticeLevel Level, NoticeStyle Style, TimeSpan Stay)
{
    // How long it is on the island once it shows: a staying notice at most its Stay, a flashing (or plain) one its look's
    // Seconds; nothing for one that does not show.
    public TimeSpan OnIsland => Level switch
    {
        NoticeLevel.Silent => TimeSpan.Zero, NoticeLevel.Persistent => Stay, _ => TimeSpan.FromSeconds(Style.Seconds)
    };
}

// How a sender's wait for a coding agent's approval or question ends (AgentShows.Wait). Tell: nobody waits, the notice only
// tells (AgentAsks.Tell) and the tool asks in its own window. Island: the wait lasts as long as the notice is on the island
// (For), and then ends as an expired one does, though not while a panel is open. Long: the tool shows its own prompt beside
// the island, so the wait lasts up to NoticeProtocol.MaxTimeoutMs, until either is answered.
public enum AgentWaitKind { Tell, Island, Long }

public readonly record struct AgentWait(AgentWaitKind Kind, TimeSpan For);

// The coding agents' moments on the island (AgentStyle): which moment a notice is, how it shows by its tool's style, and how
// long the hook of an approval or a question waits for it. Every other notice shows as its level says (General).
public static class AgentShows
{
    // The moment a notice of an agent's session is, by its key: its start, a finished turn, or an ask. An ask is a question
    // when it carries questions, or when it is the told form of one: AgentAsks.Tell takes the questions away, but the hook marks
    // a question "info" and an approval "warning" (AgentHook: Approval, Question, Told), and the category stays. Null for every
    // other notice.
    public static AgentMoment? Moment(string? replaceKey, bool questions, NoticeCategory category)
    {
        if (AgentKeys.Started(replaceKey) is not null) return AgentMoment.Start;
        if (AgentKeys.Done(replaceKey) is not null) return AgentMoment.Done;
        if (AgentKeys.Ask(replaceKey) is not null) return questions || category == NoticeCategory.Info ? AgentMoment.Question : AgentMoment.Approval;
        return null;
    }

    public static AgentMoment? Moment(Notice notice) => Moment(notice.ReplaceKey, notice.Questions.Count > 0, notice.Category);
    public static AgentMoment? Moment(NoticeMessage message) => Moment(message.ReplaceId, message.Questions is { Count: > 0 }, NoticeKeys.Category(message.Category));

    // The look of the moment a notice is, by its tool's style (DeckSettings.AgentStyleFor: a tool the settings do not know uses
    // the default); null for every notice that is not an agent's.
    public static AgentMomentLook? LookOf(Notice notice, DeckSettings settings)
        => AgentKeys.Harness(notice.ReplaceKey) is { } harness && Moment(notice) is { } moment ? settings.AgentStyleFor(harness).Of(moment) : null;

    // How a notice shows. look: the look of its moment (LookOf, or an example's), null for any other notice. Quiet times, pauses,
    // focus and the profiles' switches act later, on what shows; an application rule that silences the source is kept here.
    public static NoticeShow Of(Notice notice, NoticeAppRule? rule, DeckSettings settings, DateTimeOffset now, AgentMomentLook? look)
    {
        if (look is null) return General(notice, rule, settings, now);
        var level = NoticeLevels.Resolve(notice, rule, now);
        // The moment's Show decides the level, whatever the hook asked; a staying notice with nothing left to handle (its session
        // moved on) shows once, as NoticeLevels.Resolve has it for every notice.
        level = level == NoticeLevel.Silent || look.Show == AgentShow.None ? NoticeLevel.Silent
            : look.Show == AgentShow.Text ? NoticeLevel.Plain
            : look.Show == AgentShow.Stay && notice.SourcePresent ? NoticeLevel.Persistent : NoticeLevel.Glow;
        return new(level, Style(look, level, rule, settings, notice.Call), Stay(look, settings));
    }

    // The level a moment that shows is shown at, by its look alone: words alone at level 1, staying at level 3, flashing at 2.
    private static NoticeLevel LevelOf(AgentShow show) => show switch
    {
        AgentShow.Text => NoticeLevel.Plain, AgentShow.Stay => NoticeLevel.Persistent, _ => NoticeLevel.Glow
    };

    // Every other notice: its level (NoticeLevels.Resolve), the look of that level (the application's own, else the settings'),
    // and a staying one stays the settings' time, or its sender's (Notice.Timeout) when shorter.
    public static NoticeShow General(Notice notice, NoticeAppRule? rule, DeckSettings settings, DateTimeOffset now)
    {
        var level = NoticeLevels.Resolve(notice, rule, now);
        var most = TimeSpan.FromSeconds(settings.NoticeStaySeconds);
        return new(level, NoticeLevelStyles.Of(level, rule, settings.NoticeStyles, notice.Call), notice.Timeout is { } asked && asked < most ? asked : most);
    }

    // The look: the general one for the level (as every notice of it has), or the moment's own.
    // Words alone (level 1) have the one fixed look of that level.
    private static NoticeStyle Style(AgentMomentLook look, NoticeLevel level, NoticeAppRule? rule, DeckSettings settings, bool call)
    {
        if (!look.Own || level == NoticeLevel.Plain) return NoticeLevelStyles.Of(level, rule, settings.NoticeStyles, call);
        return (look.Look ?? new()).Copy();
    }

    // How long a staying moment stays at most: the general time, or the moment's own.
    private static TimeSpan Stay(AgentMomentLook look, DeckSettings settings) => TimeSpan.FromSeconds(look.Own ? look.StaySeconds : settings.NoticeStaySeconds);

    // How long a moment is on the island once it shows, by its look alone (Of says the same of a notice with that look): nothing
    // when it does not show or its application is silenced, else the flashing time or the longest stay.
    public static TimeSpan OnIsland(AgentMomentLook look, NoticeAppRule? rule, DeckSettings settings)
    {
        if (look.Show == AgentShow.None || rule?.Level == NoticeLevel.Silent) return TimeSpan.Zero;
        var level = LevelOf(look.Show);
        return new NoticeShow(level, Style(look, level, rule, settings, false), Stay(look, settings)).OnIsland;
    }

    // How the hook of an approval or a question that waits for an answer is answered (rule: the user's rule for its
    // application); null for any other message, which waits as it asked.
    // - A tool that holds its own prompt back while the hook waits (NoticeMessage.Holds): unless the user chose to answer it on
    //   the island (AgentAsks.OnlyTold), the island only tells. Chosen, the hook waits exactly as long as the notice is on the
    //   island; a moment that does not show there (or whose application is silenced) is only told, since nobody could answer it.
    // - A tool that shows its own prompt beside the island: the hook waits up to the longest time a sender may, so that the ask
    //   can still be answered on the notices page until it is answered in the tool (AgentCenter closes it then).
    public static AgentWait? Wait(DeckSettings settings, NoticeMessage ask, NoticeAppRule? rule)
    {
        if (ask.Wait != true || AgentKeys.Ask(ask.ReplaceId) is not var (harness, _) || Moment(ask) is not { } moment) return null;
        if (AgentAsks.OnlyTold(settings, ask)) return new(AgentWaitKind.Tell, TimeSpan.Zero);
        if (ask.Holds != true) return new(AgentWaitKind.Long, TimeSpan.FromMilliseconds(NoticeProtocol.MaxTimeoutMs));
        var shown = OnIsland(settings.AgentStyleFor(harness).Of(moment), rule, settings);
        return shown > TimeSpan.Zero ? new(AgentWaitKind.Island, shown) : new(AgentWaitKind.Tell, TimeSpan.Zero);
    }
}
