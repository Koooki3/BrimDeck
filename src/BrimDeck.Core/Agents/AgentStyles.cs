using BrimDeck.Core.Notices;

namespace BrimDeck.Core.Agents;

// The moments of a coding agent's session that may show on the island: its start, a finished turn, an approval it waits
// for and a question it asks.
public enum AgentMoment { Start, Done, Approval, Question }

// Whether a moment shows on the island and for how long: not at all, for a while (as a level-2 notice does) or until it is
// handled (as a level-3 notice does).
public enum AgentShow { None, Flash, Stay }

// How one moment shows. Own false is the general style: what the notices' "通用" page holds for the level that Show names
// (NoticeLevelStyles.Flash or Stay, and DeckSettings.NoticeStaySeconds for how long a staying one stays at most). Own true is
// the moment's own: Look's effect, color and sound, its Seconds while Show is Flash, and StaySeconds while Show is Stay. Look's
// Icon is not offered: a moment with a look of its own always shows the tool's icon.
public sealed class AgentMomentLook
{
    // How long a staying notice of its own look may stay, in seconds.
    public static readonly int[] StaySteps = [30, 60, 120, 180, 300, 600, 1800];
    public const int DefaultStaySeconds = 60;

    public AgentShow Show { get; set; }
    public bool Own { get; set; }
    public NoticeStyle Look { get; set; } = new();
    public int StaySeconds { get; set; } = DefaultStaySeconds;

    // The look a moment starts with when it is first given one of its own: the level's default (level 3 plays the liquid too).
    public static NoticeStyle Fresh(AgentShow show) => new() { Liquid = show == AgentShow.Stay };

    public AgentMomentLook Copy() => new() { Show = Show, Own = Own, Look = (Look ?? new()).Copy(), StaySeconds = StaySeconds };

    internal void Normalize()
    {
        if (!Enum.IsDefined(Show)) Show = AgentShow.None;
        Look ??= new();
        Look.Normalize();
        Look.Icon = true;
        StaySeconds = StaySteps.MinBy(step => Math.Abs(step - StaySeconds));
    }
}

// A named set of looks, one for each moment, that any number of tools may use (DeckSettings.AgentStyles, AgentStyleOf). The
// first one is the default, which every tool uses until it is given another: its Id is DefaultId and it has no name of its
// own (the settings page calls it "默认").
public sealed class AgentStyle
{
    public const string DefaultId = "default";
    public const int MaxName = 40;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public AgentMomentLook Start { get; set; } = new();
    public AgentMomentLook Done { get; set; } = new() { Show = AgentShow.Flash };
    public AgentMomentLook Approval { get; set; } = new() { Show = AgentShow.Stay };
    public AgentMomentLook Question { get; set; } = new() { Show = AgentShow.Stay };

    public bool IsDefault => Id == DefaultId;

    public AgentMomentLook Of(AgentMoment moment) => moment switch
    {
        AgentMoment.Start => Start, AgentMoment.Done => Done, AgentMoment.Approval => Approval, _ => Question
    };

    // The style every tool starts with: a finished turn shows as the general level 2, an approval and a question as the
    // general level 3, and a session's start does not show. This is how the island showed them before there were styles.
    public static AgentStyle Default() => new() { Id = DefaultId };

    public AgentStyle Copy() => new() { Id = Id, Name = Name, Start = Start.Copy(), Done = Done.Copy(), Approval = Approval.Copy(), Question = Question.Copy() };

    internal void Normalize()
    {
        Id = (Id ?? "").Trim();
        Name = (Name ?? "").Trim();
        if (Name.Length > MaxName) Name = Name[..MaxName];
        Start ??= new(); Done ??= new() { Show = AgentShow.Flash }; Approval ??= new() { Show = AgentShow.Stay }; Question ??= new() { Show = AgentShow.Stay };
        Start.Normalize(); Done.Normalize(); Approval.Normalize(); Question.Normalize();
    }

    // The styles as the settings keep them: the default first and there always, each with an id of its own.
    public static List<AgentStyle> Normalize(List<AgentStyle>? styles)
    {
        var kept = new List<AgentStyle>();
        foreach (var style in styles ?? [])
        {
            if (style is null) continue;
            style.Normalize();
            if (style.Id.Length == 0 || kept.Any(known => known.Id == style.Id)) continue;
            kept.Add(style);
        }
        var first = kept.FirstOrDefault(style => style.IsDefault);
        if (first is null) kept.Insert(0, Default());
        else if (kept[0] != first) { kept.Remove(first); kept.Insert(0, first); }
        return kept;
    }
}
