using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// The motion a theme gives BrimDeck's own windows: slow ambient light on the island (a breathing rim, colors drifting
// along the rim, a scan line now and then, a rare soft sag of the neon), and how the pointer is answered: a mark on the control
// it hovers, drawn on the control's own visible shape; a press that answers on the button going down, holds while it is held
// and completes (or backs out) on release; and a short accent where keyboard focus lands. Nothing follows the pointer.
// The file's "motion" section is merged field by field along the base chain, like the effects, and every value is held to
// MotionSafety's limits, so no theme file can make anything flash. Nothing here runs by itself: BrimDeck only animates while
// MotionGate allows it.

// The mark on a hovered control. reveal: a faint fill and a 1 px edge lit from the top (Fluent); lift: a soft shadow outside
// the shape and a light top edge (a light theme's raised card); underline: a subtle fill and a 2 px bar along the bottom
// (Primer); caret: an editor's line highlight and a caret bar at the left; brackets: four HUD corner brackets that snap on in
// steps; sheen: a two-color tint and a fine gradient edge; glow: a warm inner glow and a glint at a corner; lens: light caught
// at the top of a glass bead and a bright rim (liquid glass); wave: a faint tint and a gentle wave rolling in along the bottom
// (island holiday); slot: a square, solid-edged highlight, as an inventory slot under the pointer (pixel blocks).
public enum HoverFx { None, Reveal, Lift, Underline, Caret, Brackets, Sheen, Glow, Lens, Wave, Slot }
// The press. shade: the shape darkens or brightens a little and its edge firms; sink: the shadow collapses and the shape is
// shaded as if pushed in; indicator: the bottom bar turns the highlight color; select: a selection sweeps across from the
// caret; lock: the brackets clamp onto the shape with a chromatic ghost and a short glitch slice, and a scan line passes on
// release; sparkle: the tint deepens and a few stars twinkle on the corners on release; ember: a warm glow swells from the
// middle and fireflies rise from the top on release; bevel: the block's bevel turns over, shaded on top and lit below, as a
// pixel-art button pressed in; jelly: the light on the shape squashes wider and lower as a drop of glass pressed, shaded only
// along its bottom so the top keeps its highlight, and springs back past its shape once on release (liquid glass); splash: a
// ring of water spreads out from the shape's own edge as it goes down, and a second, fainter one as a completed press lets
// go (island holiday).
public enum PressFx { None, Shade, Sink, Indicator, Select, Lock, Sparkle, Ember, Bevel, Jelly, Splash }
// A short accent where keyboard focus lands, over the focus outline the control keeps: a ring, a soft glow, brackets or a caret.
public enum FocusFx { None, Ring, Glow, Brackets, Caret }
// What a completed press leaves for a moment, from the control's own edges (never where the pointer is): dust (soft motes),
// pixel (small squares, as a contribution graph), spark (short dashes), star (four-point twinkles on the corners), firefly
// (warm lights rising slowly from the top edge), neon (round motes in two neon colors), rain (a few fine slanted streaks
// falling from the bottom edge, as the night city's rain), bubble (three to five small bubbles rising from the bottom edge).
public enum ParticleFx { None, Dust, Pixel, Spark, Star, Firefly, Neon, Rain, Bubble }

// Style names in theme files, with the names of earlier versions read as the closest new style.
public static class MotionStyles
{
    private static readonly Dictionary<string, HoverFx> HoverAliases = new(StringComparer.OrdinalIgnoreCase) { ["spot"] = HoverFx.Reveal, ["edge"] = HoverFx.Underline, ["neon"] = HoverFx.Brackets };
    private static readonly Dictionary<string, PressFx> PressAliases = new(StringComparer.OrdinalIgnoreCase) { ["pulse"] = PressFx.Shade, ["ripple"] = PressFx.Shade, ["ring"] = PressFx.Lock };
    private static readonly Dictionary<string, FocusFx> FocusAliases = new(StringComparer.OrdinalIgnoreCase) { ["neon"] = FocusFx.Brackets };

    public static HoverFx Hover(string? value, HoverFx fallback) => Parse(value, HoverAliases, fallback);
    public static PressFx Press(string? value, PressFx fallback) => Parse(value, PressAliases, fallback);
    public static FocusFx Focus(string? value, FocusFx fallback) => Parse(value, FocusAliases, fallback);
    public static ParticleFx Particles(string? value, ParticleFx fallback) => Parse(value, null, fallback);
    public static SpringTier Spring(string? value, SpringTier fallback) => Parse(value, null, fallback);

    // The style names a theme file may use for each kind, for the warning about one it does not know; null for a field that
    // takes no style name. A blank value is no name at all and is never warned about (the base's is kept).
    public static string[]? Names(string field) => field switch
    {
        "hover" => EnumNames<HoverFx>(), "press" => EnumNames<PressFx>(), "focus" => EnumNames<FocusFx>(),
        "particles" => EnumNames<ParticleFx>(), "spring" => EnumNames<SpringTier>(), _ => null
    };
    public static bool Known(string field, string? value) => string.IsNullOrWhiteSpace(value) || field switch
    {
        "hover" => TryParse<HoverFx>(value, HoverAliases, out _), "press" => TryParse<PressFx>(value, PressAliases, out _),
        "focus" => TryParse<FocusFx>(value, FocusAliases, out _), "particles" => TryParse<ParticleFx>(value, null, out _),
        "spring" => TryParse<SpringTier>(value, null, out _), _ => true
    };
    private static string[] EnumNames<T>() where T : struct, Enum => [.. Enum.GetNames<T>().Select(name => name.ToLowerInvariant())];

    private static T Parse<T>(string? value, Dictionary<string, T>? aliases, T fallback) where T : struct, Enum
        => TryParse(value, aliases, out T style) ? style : fallback;
    // A name only: numbers ("7") are not styles, whatever the enum would make of them.
    private static bool TryParse<T>(string? value, Dictionary<string, T>? aliases, out T style) where T : struct, Enum
    {
        style = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        value = value.Trim();
        if (!char.IsLetter(value[0])) return false;
        if (aliases is not null && aliases.TryGetValue(value, out style)) return true;
        return Enum.TryParse(value, true, out style) && Enum.IsDefined(style);
    }
}

// Periods and lengths are seconds; 0 turns an effect off.
public sealed record AmbientMotion(double Breathe, double BreatheDepth, double Drift, double Sweep, double SweepOpacity, double Flicker, double FlickerDepth)
{
    public static readonly AmbientMotion None = new(0, 0, 0, 0, 0, 0, 0);
    public bool Any => Breathe > 0 && BreatheDepth > 0 || Drift > 0 || Sweep > 0 && SweepOpacity > 0 || Flicker > 0 && FlickerDepth > 0;

    // The ambient light at a time in seconds. At time 0 every value is at rest (Rim 1, no sweep), so starting the clock never
    // jumps. Allocation-free: it runs on every ambient frame.
    public AmbientFrame At(double t)
    {
        if (!double.IsFinite(t) || t < 0) t = 0;
        double rim = 1, drift = 0, sweep = -1, sweepOpacity = 0;
        // A cosine from the top, so the light only ever dims a little from its resting brightness and comes back.
        if (Breathe > 0 && BreatheDepth > 0) rim = 1 - BreatheDepth * (.5 - .5 * Math.Cos(2 * Math.PI * t / Breathe));
        if (Flicker > 0 && FlickerDepth > 0)
        {
            // One soft dip per interval, at a place in it that changes from one interval to the next.
            double length = MotionSafety.FlickerLength, k = Math.Floor(t / Flicker);
            double start = k * Flicker + Scatter(k) * Math.Max(0, Flicker - length);
            if (t >= start && t < start + length)
            {
                double s = Math.Sin(Math.PI * (t - start) / length), dip = FlickerDepth * s * s;
                rim *= 1 - dip;
            }
        }
        // The rim's colors travel one width per Drift seconds; the brush reflects, so a loop of two widths is seamless.
        if (Drift > 0) drift = t / Drift % 2;
        if (Sweep > 0 && SweepOpacity > 0)
        {
            // At the end of each interval, so the first pass comes a while after the light starts.
            double x = (t % Sweep - (Sweep - MotionSafety.SweepLength)) / MotionSafety.SweepLength;
            if (x is >= 0 and < 1)
            {
                sweep = Curves.Bezier(.45, 0, .25, 1, x);
                double s = Math.Sin(Math.PI * x);
                sweepOpacity = SweepOpacity * s * s;
            }
        }
        return new AmbientFrame(rim, drift, sweep, sweepOpacity);
    }

    // A fixed pseudo-random fraction in [0.1, 0.9] for an interval index.
    private static double Scatter(double k)
    {
        ulong h = (ulong)(long)k * 0x9E3779B97F4A7C15UL;
        h ^= h >> 29; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 32;
        return .1 + .8 * (h % 10_000) / 10_000.0;
    }
}

// Rim multiplies the theme's rim opacity; Drift moves the rim colors (0 to 2 widths); Sweep is where the scan line is, from 0
// (top) to 1 (bottom), or -1 while none passes, with SweepOpacity its strength. The glow (the island's shadow) never changes:
// any change to it has WPF blur it again (AmbientGlow).
public readonly record struct AmbientFrame(double Rim, double Drift, double Sweep, double SweepOpacity);

// Colors are theme color keys ("accent", "rim", "shadow", ...), "#RRGGBB" colors, or "system" for the Windows accent color.
// Color is the main mark (hover and focus); Secondary its second tone (a gradient's end, a shadow, a ghost, a neutral bar);
// Highlight the color of the moment of a press (a scan line, an indicator, a selection, sparkles, fireflies).
// ParticleStrength is how strongly the particles a completed press leaves show (0: none); the theme file calls it "trail".
// Pace scales every interaction duration. Steps quantizes the motion into that many hard steps (0: smooth), for a mechanical
// theme. Spring is how much the theme's springs give (SpringTier), always at the monitor page's frequency.
// The lengths a theme may set itself, in milliseconds, 0 for the built-in ones: ParticleMs how long the particles live (each keeps its own small spread), SliceMs the lock press's glitch slice and ScanMs
// its scan line, SplashMs each of the splash press's rings. They change only how long a beat holds; the flashes stay rationed as before.
public sealed record ThemeMotion(AmbientMotion Ambient, HoverFx Hover, double HoverStrength, PressFx Press, double PressStrength,
    double ParticleStrength, FocusFx Focus, double Pace, string Color, string Secondary, ParticleFx Particles = ParticleFx.None, int Steps = 0, string Highlight = "accent",
    SpringTier Spring = SpringTier.Default, int ParticleMs = 0, int SliceMs = 0, int ScanMs = 0, int SplashMs = 0)
{
    public const string SystemAccent = "system";
    // Without a motion section anywhere in the base chain, nothing is drawn over the controls: they keep their own hover and
    // press looks, as the default dark and light themes do.
    public static readonly ThemeMotion Default = new(AmbientMotion.None, HoverFx.None, .12, PressFx.None, .18, 0, FocusFx.None, 1, "accent", "accent");
    public bool AnyInteraction => Hover != HoverFx.None && HoverStrength > 0 || Press != PressFx.None && PressStrength > 0 || ParticleStrength > 0 && Particles != ParticleFx.None || Focus != FocusFx.None;

    // "system" follows Windows: its accent color and the quiet Fluent answers (a light theme's lift and sink stay), with no
    // ambient light, particles or steps. The base theme's strengths and pace stay, and a base without answers
    // (the default dark and light themes) keeps none.
    public ThemeMotion ForSystem() => this with
    {
        Ambient = AmbientMotion.None,
        Hover = Hover switch { HoverFx.None => HoverFx.None, HoverFx.Lift => HoverFx.Lift, _ => HoverFx.Reveal },
        Press = Press switch { PressFx.None => PressFx.None, PressFx.Sink => PressFx.Sink, _ => PressFx.Shade },
        ParticleStrength = 0, Particles = ParticleFx.None, Steps = 0, Focus = Focus == FocusFx.None ? FocusFx.None : FocusFx.Ring, Spring = SpringTier.Default,
        Color = SystemAccent, Secondary = Hover == HoverFx.Lift ? Secondary : SystemAccent, Highlight = SystemAccent
    };

    // A motion color as the palette draws it: a key of the palette, a color, or the Windows accent (systemAccent; the palette's
    // accent when unknown). Kept readable on the surface like any color chosen outside the theme.
    public static ThemeColor ResolveColor(PanelPalette palette, string value, ThemeColor? systemAccent = null)
    {
        ThemeColor color;
        if (string.Equals(value, SystemAccent, StringComparison.OrdinalIgnoreCase)) color = systemAccent ?? palette["accent"];
        else if (palette.Colors.Keys.FirstOrDefault(key => string.Equals(key, value, StringComparison.OrdinalIgnoreCase)) is { } key) color = palette[key];
        else if (!ThemeColor.TryParse(value, out color)) color = palette["accent"];
        return palette.Readable(color.Over(palette.Surface), PanelThemes.GraphicContrast);
    }
}

// The limits every theme is held to. Brightness never changes faster than FastestHz allows (WCAG 2.3: no more than three
// flashes in any second); the built-in themes stay below one change a second.
public static class MotionSafety
{
    public const double MaxFlashHz = 3;
    public const double BreatheMin = 3, BreatheMax = 30, BreatheDepthMax = .35, DriftMin = 4, DriftMax = 60;
    public const double SweepMin = 6, SweepMax = 120, SweepLength = 2.4, SweepOpacityMax = .12;
    public const double FlickerMin = 20, FlickerMax = 300, FlickerLength = 1.2, FlickerDepthMax = .15;
    public const double HoverMax = .3, PressMax = .35, TrailMax = .6, PaceMin = .6, PaceMax = 1.6;
    // Stepped motion: 0 is smooth, otherwise 2 to 8 steps. A step moves a mark; brightness changes that read as a flash (a glitch
    // slice, a scan line) are rationed by FlashBudget to PressFlashes in any second, however fast the clicks come.
    public const int StepsMin = 2, StepsMax = 8, PressFlashes = 2;

    public const int ParticleMsMin = 300, ParticleMsMax = 2400, SliceMsMin = 50, SliceMsMax = 160, ScanMsMin = 100, ScanMsMax = 400, SplashMsMin = 300, SplashMsMax = 800;

    // A theme's length in milliseconds: 0 (or less) keeps the built-in one; anything else lies within its range.
    public static int Milliseconds(double? value, int min, int max, int fallback)
        => value is not { } v || !double.IsFinite(v) ? fallback : v <= 0 ? 0 : (int)Math.Round(Math.Clamp(v, min, max));

    public static int Steps(int? value, int fallback) => value is not { } v ? fallback : v < StepsMin ? 0 : Math.Min(v, StepsMax);

    // A period: 0 (or less) turns the effect off; anything else lies within its range.
    public static double Period(double? value, double min, double max, double fallback)
        => value is not { } v || !double.IsFinite(v) ? fallback : v <= 0 ? 0 : Math.Clamp(v, min, max);
    public static double Amount(double? value, double max, double fallback) => value is { } v && double.IsFinite(v) ? Math.Clamp(v, 0, max) : fallback;

    // The quickest cycle of brightness the ambient light can make, in cycles per second.
    public static double FastestHz(AmbientMotion a) => Math.Max(Math.Max(
        a.Breathe > 0 && a.BreatheDepth > 0 ? 1 / a.Breathe : 0,
        a.Flicker > 0 && a.FlickerDepth > 0 ? 1 / FlickerLength : 0),
        a.Sweep > 0 && a.SweepOpacity > 0 ? 1 / SweepLength : 0);

    // The most flashes (a rise and a fall of at least `threshold`) in any one-second window over the given span, in the rim's
    // brightness or the scan line's, sampled at 120 Hz.
    public static int PeakFlashes(AmbientMotion a, double seconds = 120, double threshold = .01)
    {
        int peak = 0;
        foreach (var channel in new Func<AmbientFrame, double>[] { f => f.Rim, f => f.SweepOpacity })
            peak = Math.Max(peak, PeakFlashes(a, channel, seconds, threshold));
        return peak;
    }

    private static int PeakFlashes(AmbientMotion a, Func<AmbientFrame, double> channel, double seconds, double threshold)
    {
        const double rate = 120;
        var turns = new List<double>();
        {
            double last = channel(a.At(0)), extreme = last; int direction = 0;
            for (int i = 1; i <= seconds * rate; i++)
            {
                double t = i / rate, v = channel(a.At(t));
                int now = Math.Sign(v - last);
                if (now != 0 && now != direction)
                {
                    if (direction != 0 && Math.Abs(last - extreme) >= threshold) { turns.Add(t); extreme = last; }
                    else if (direction == 0) extreme = last;
                    direction = now;
                }
                last = v;
            }
        }
        turns.Sort();
        int peak = 0;
        for (int i = 0, j = 0; i < turns.Count; i++)
        {
            while (turns[i] - turns[j] > 1) j++;
            peak = Math.Max(peak, i - j + 1);
        }
        // Two turns make one flash.
        return (peak + 1) / 2;
    }
}

// Whether motion may run now. Animations, SystemAnimations and HighContrast make the app-wide rule (Soft.Enabled): BrimDeck's
// setting, Windows' "animation effects", and no motion in high contrast. Ambient light is a loop, so it also needs the island
// on screen, the session in front of the user with its display on, and power to spare; the answers to the pointer only need
// motion to be allowed. Covered: a maximized or full-screen window is in front on the island's monitor, where the user's
// wallpaper pauses too (7c-6), so the loop stops there as well.
public readonly record struct MotionConditions(bool Animations, bool SystemAnimations, bool HighContrast, bool Visible, bool Suppressed,
    bool PoweringOff, bool Locked, bool BatterySaver, bool HasMaterial, bool DisplayOff = false, bool Covered = false)
{
    public bool MotionAllowed => Allowed(Animations, SystemAnimations, HighContrast);
    // The rule itself, for Soft.Enabled and these conditions alike.
    public static bool Allowed(bool appSetting, bool highContrast) => appSetting && !highContrast;
    public static bool Allowed(bool animations, bool systemAnimations, bool highContrast) => animations && systemAnimations && !highContrast;
    // Whether text too long for its place (a song's title, the current lyric) scrolls to show the rest. Scrolling is how that text
    // is read, not a flourish, so high contrast, which is about colors, does not stop it; the app's setting still does.
    public static bool Scrolls(bool appSetting) => appSetting;
    public static bool Scrolls(bool appSetting, bool systemAnimations) => appSetting && systemAnimations;
}

// How strongly parts of a hover mark are drawn (InteractionFx.Draw), from the theme's strength and the mark's presence (0 to 1).
public static class HoverMarkOpacity
{
    // lift: the light top edge of a raised card on a light theme. It fades with the strength as the shadow does, to nothing at
    // zero, and reaches 0.9 only at the strongest a theme may be.
    public static double LiftHighlight(double strength, double presence)
        => .9 * Math.Clamp(strength, 0, MotionSafety.HoverMax) / MotionSafety.HoverMax * Math.Clamp(presence, 0, 1);
}

public static class MotionGate
{
    public static bool Interaction(in MotionConditions c, ThemeMotion motion) => c.MotionAllowed && motion.AnyInteraction;
    public static bool Ambient(in MotionConditions c, ThemeMotion motion) => c.MotionAllowed
        && c.Visible && !c.Suppressed && !c.PoweringOff && !c.Locked && !c.DisplayOff && !c.BatterySaver && !c.Covered && c.HasMaterial && motion.Ambient.Any;
}

// The interaction durations in milliseconds, from the animation length chosen in settings (100 to 1000 ms, 360 by default) and
// the theme's pace: at the default a hover arrives in about the monitor's hover time (Eased.Hover), a press goes down in under
// a tenth of a second and lets go in under a fifth, and what a completed press leaves lasts about half a second.
// HoverOut: a hover leaving, in seven tenths of its arrival (Eased.HoverOut); a stepped theme draws its way out in half of
// HoverOut (InteractionFx.LeavingPresence), so its HoverOut is twice that. PressIn: the button going down. PressOut: letting go. Press: what a completed press leaves (particles, a scan line).
// Glitch: the length of a glitch slice, a few frames. Scan: the scan line's pass (0: four fifths of PressOut).
public readonly record struct MotionTiming(int HoverIn, int HoverOut, int Glide, int Press, int Focus, int PressIn, int PressOut, int Glitch, int Scan = 0)
{
    public static MotionTiming From(int animationDuration, double pace)
    {
        double d = AnimationLength.Clamp(animationDuration) * Math.Clamp(double.IsFinite(pace) ? pace : 1, MotionSafety.PaceMin, MotionSafety.PaceMax);
        static int Ms(double value, double min, double max) => AnimationLength.Ms(value, min, max);
        return new(Ms(d * .45, 80, 450), Ms(d * .63, 112, 630), Ms(d * .6, 90, 600), Ms(d * 1.4, 240, 1400), Ms(d * 1.6, 300, 1600),
            Ms(d * .22, 40, 200), Ms(d * .5, 80, 450), Ms(d * .2, 50, 90));
    }

    // What the windows use (motion-review C5): the answers to the pointer and the keyboard keep their own pace, whatever the
    // panel's animation length, as the monitor page's hover does: the timings at the default length, with a smooth theme's
    // hover coming in the monitor's hover time (Eased.Hover) times its pace and going in seven tenths of it (Eased.HoverOut). A
    // stepped theme keeps its quick arrival and its stepped way out (F14), so it still reads as mechanical.
    public static MotionTiming For(double pace, int steps)
    {
        var timing = From(AnimationLength.Default, pace);
        if (steps >= MotionSafety.StepsMin) return timing;
        int hover = AnimationLength.Ms(Eased.Hover * 1000 * Math.Clamp(double.IsFinite(pace) ? pace : 1, MotionSafety.PaceMin, MotionSafety.PaceMax), 80, 450);
        return timing with { HoverIn = hover, HoverOut = AnimationLength.Ms(hover * Eased.HoverOut / Eased.Hover, 56, 315) };
    }
}

// The animation length chosen in settings (DeckSettings.AnimationDuration), in milliseconds: its default and its range, and the
// rounding every duration derived from it takes. The one place these numbers live.
public static class AnimationLength
{
    public const int Default = 360, Min = 100, Max = 1000;
    public static int Clamp(int milliseconds) => Math.Clamp(milliseconds, Min, Max);
    // A derived duration held to its own range, in whole milliseconds.
    public static int Ms(double value, double min, double max) => (int)Math.Round(Math.Clamp(value, min, max));
}

// Progress along a timeline: smooth, or in hard steps that jump at the start of each step (so the first frame already moves).
public static class MotionCurve
{
    public static double Linear(double elapsed, double duration) => duration <= 0 ? 1 : Math.Clamp(elapsed / duration, 0, 1);
    public static double Step(double t, int steps) => steps < MotionSafety.StepsMin || t <= 0 || t >= 1 ? Math.Clamp(t, 0, 1) : Math.Ceiling(t * steps) / steps;
    // The theme's curve: steps (linear within them) or the soft landing the rest of BrimDeck uses (Soft.Out).
    public static double Ease(double t, int steps = 0) => steps >= MotionSafety.StepsMin ? Step(t, steps) : Curves.Bezier(.22, .8, .28, 1, Math.Clamp(t, 0, 1));
    // For what fades out: the slow start of Soft.InOut, or steps.
    public static double EaseOut(double t, int steps) => steps >= MotionSafety.StepsMin ? Step(t, steps) : Curves.Bezier(.45, 0, .25, 1, Math.Clamp(t, 0, 1));
    // A hover mark leaving (motion-review F13): the soft landing what arrives takes, leaving at once, or steps. Its flat end is
    // taken as the end, so the mark is gone exactly when its time is up rather than a rounding error later.
    public static double HoverOut(double t, int steps) { double e = Ease(t, steps); return e > 1 - 1e-9 ? 1 : e; }
}

// Rations what reads as a flash (a glitch slice, a scan line): at most MotionSafety.PressFlashes start in
// any one second, however fast the clicks come; the others are left out and the press still answers with its steady marks.
// Shared is the app's own budget, which every window's flashes also spend, so two windows together stay within it; a budget made over it takes from both or from neither, and clearing it leaves Shared alone.
public sealed class FlashBudget
{
    public static FlashBudget Shared { get; } = new();
    private readonly double[] _starts = new double[MotionSafety.PressFlashes];
    private readonly FlashBudget? _shared;
    private int _next;
    public FlashBudget(FlashBudget? shared = null) { _shared = shared; Array.Fill(_starts, double.NegativeInfinity); }
    // The oldest of the last few starts must be over a second ago.
    public bool Available(double now) => now - _starts[_next] >= 1 && (_shared?.Available(now) ?? true);
    public bool TryTake(double now)
    {
        if (!Available(now)) return false;
        _shared?.TryTake(now);
        _starts[_next] = now;
        _next = (_next + 1) % _starts.Length;
        return true;
    }
    public void Clear() { Array.Fill(_starts, double.NegativeInfinity); _next = 0; }
}

// A press on one control, from the button going down to the end of what it leaves. Times are seconds on one clock.
// Down: the press goes down at once and is held while the button is (Held, 0 to 1); if the pointer leaves the control while
// it is held the press backs off and comes back when it returns (Armed). Released on the control it completes (Committed):
// the held state lets go and the flourish plays; released elsewhere, or when the capture is lost, it only lets go.
public sealed class PressTrack
{
    public double DownAt { get; private set; } = double.NaN;
    public double UpAt { get; private set; } = double.NaN;
    public bool Down => !double.IsNaN(DownAt) && double.IsNaN(UpAt);
    public bool Committed { get; private set; }
    public bool Armed { get; private set; }
    public bool Glitch { get; private set; }
    public bool Scan { get; private set; }
    // The share of the way down the first pressed frame shows.
    public const double Click = .45;
    private double _hold, _holdFrom, _holdSince;

    public void Press(double now, double from, bool glitch)
    {
        DownAt = now; UpAt = double.NaN; Committed = false; Armed = true; Glitch = glitch; Scan = false;
        _holdFrom = Math.Clamp(from, 0, 1); _holdSince = now; _hold = _holdFrom;
    }

    // The pointer moved while held: off the control the press backs off; back on it, it goes down again.
    public void Arm(double now, bool inside, MotionTiming timing, int steps)
    {
        if (!Down || inside == Armed) return;
        _holdFrom = HeldAt(now, timing, steps); _holdSince = now; Armed = inside;
    }

    public void Release(double now, bool inside, bool scan, MotionTiming timing, int steps)
    {
        if (!Down) return;
        _hold = HeldAt(now, timing, steps);
        UpAt = now; Committed = inside && Armed; Scan = Committed && scan;
    }

    public void Clear() { DownAt = UpAt = double.NaN; Committed = Armed = Glitch = Scan = false; _hold = 0; }

    private double HeldAt(double now, MotionTiming timing, int steps)
    {
        double t = MotionCurve.Linear(now - _holdSince, (Armed ? timing.PressIn : timing.PressOut) / 1000.0);
        double target = Armed ? 1 : 0;
        // Going down, the first frame already takes a good part of the way (Click): the press is felt at once, as a key that
        // gives, and the rest settles within PressIn. Letting go has no such jump.
        double e = MotionCurve.Ease(t, steps);
        if (Armed) e = Click + (1 - Click) * e;
        return _holdFrom + (target - _holdFrom) * e;
    }

    // The press at a time. Held: how far down (0 to 1). Release: 0 to 1 through letting go (-1 while held or never released).
    // Flourish: 0 to 1 through what a completed press leaves (-1 when none). GlitchOn and ScanAt: the glitch slice shows, and
    // where the scan line is from 0 (top) to 1 (bottom), -1 when none.
    public PressFrame At(double now, MotionTiming timing, int steps)
    {
        if (double.IsNaN(DownAt)) return PressFrame.None;
        bool glitchOn = Glitch && now - DownAt < timing.Glitch / 1000.0;
        if (Down) return new PressFrame(HeldAt(now, timing, steps), -1, -1, glitchOn, -1);
        double release = MotionCurve.Linear(now - UpAt, timing.PressOut / 1000.0);
        double held = _hold * (1 - MotionCurve.EaseOut(release, steps));
        double flourish = Committed ? MotionCurve.Linear(now - UpAt, timing.Press / 1000.0) : -1;
        double scanLength = ScanLength(timing);
        double scan = Scan && now - UpAt < scanLength ? MotionCurve.Step(Math.Max(.001, (now - UpAt) / scanLength), Math.Max(4, steps)) : -1;
        if (flourish >= 1) flourish = -1;
        return new PressFrame(held, release, flourish, glitchOn, scan);
    }

    private static double ScanLength(MotionTiming timing) => timing.Scan > 0 ? timing.Scan / 1000.0 : timing.PressOut / 1000.0 * .8;

    // Whether anything of the press is still drawn.
    public bool Alive(double now, MotionTiming timing)
        => Down || !double.IsNaN(UpAt) && (now - UpAt < timing.PressOut / 1000.0 || Committed && now - UpAt < Math.Max(timing.Press / 1000.0, Scan ? ScanLength(timing) : 0));
}

public readonly record struct PressFrame(double Held, double Release, double Flourish, bool GlitchOn, double ScanAt)
{
    public static readonly PressFrame None = new(0, -1, -1, false, -1);
}

// The "motion" section of a theme file. Everything is optional and comes from the base theme when left out. A value BrimDeck
// cannot use (a word where a number goes, a style it does not know) is left out too and listed as a warning (PanelThemes.Warnings):
// a motion value is never worth refusing the whole theme, its colors and its other looks included.
[JsonConverter(typeof(PanelThemeMotionConverter))]
public sealed class PanelThemeMotion
{
    public PanelThemeAmbient? Ambient { get; set; }
    // none, reveal, lift, underline, caret, brackets, sheen, glow, lens, wave, slot (HoverFx); earlier names: spot, edge, neon
    public string? Hover { get; set; }
    public double? HoverStrength { get; set; }
    // none, shade, sink, indicator, select, lock, sparkle, ember, bevel, jelly, splash (PressFx); earlier names: pulse, ripple, ring
    public string? Press { get; set; }
    public double? PressStrength { get; set; }
    // 0 to 0.6: how strongly the particles a completed press leaves show (0: none)
    public double? Trail { get; set; }
    // none, dust, pixel, spark, star, firefly, neon, rain, bubble
    public string? Particles { get; set; }
    // none, ring, glow, brackets, caret (FocusFx); earlier name: neon
    public string? Focus { get; set; }
    public double? Pace { get; set; }
    // 0 (smooth) or 2 to 8 hard steps
    public double? Steps { get; set; }
    public string? Color { get; set; }
    public string? Secondary { get; set; }
    public string? Highlight { get; set; }
    // firm, default, jelly (SpringTier): how much the springs give, damping 0.85, 0.70 or 0.50 at 16 rad/s
    public string? Spring { get; set; }
    // The theme's own lengths in milliseconds, 0 for the built-in ones: the particles
    // (300 to 2400), the lock press's glitch slice (50 to 160) and scan line (100 to 400), each splash ring (300 to 800)
    public double? ParticleMs { get; set; }
    public double? SliceMs { get; set; }
    public double? ScanMs { get; set; }
    public double? SplashMs { get; set; }
    // The values read from the file and left out, each with why. Not written back.
    [JsonIgnore] public List<string> Problems { get; } = [];
}

public sealed class PanelThemeAmbient
{
    public double? Breathe { get; set; }
    public double? BreatheDepth { get; set; }
    public double? Drift { get; set; }
    public double? Sweep { get; set; }
    public double? SweepOpacity { get; set; }
    public double? Flicker { get; set; }
    public double? FlickerDepth { get; set; }
}

// Reads the motion section field by field: a field of the wrong type is left out with a problem rather than failing the file.
// Names are matched without regard to case, as in the rest of the file; members it does not know are skipped.
internal sealed class PanelThemeMotionConverter : JsonConverter<PanelThemeMotion>
{
    public override PanelThemeMotion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var motion = new PanelThemeMotion();
        var problems = motion.Problems;
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            string raw = Raw(ref reader);
            problems.Add(Loc.T($"motion 应为对象，现在是 {raw}，已忽略", $"\"motion\" must be an object, not {raw}; it is ignored"));
            return motion;
        }
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            switch (name.ToLowerInvariant())
            {
                case "ambient": motion.Ambient = Ambient(ref reader, problems); break;
                case "hover": motion.Hover = Text(ref reader, "hover", problems); break;
                case "hoverstrength": motion.HoverStrength = Number(ref reader, "hoverStrength", problems); break;
                case "press": motion.Press = Text(ref reader, "press", problems); break;
                case "pressstrength": motion.PressStrength = Number(ref reader, "pressStrength", problems); break;
                case "trail": motion.Trail = Number(ref reader, "trail", problems); break;
                case "particles": motion.Particles = Text(ref reader, "particles", problems); break;
                case "focus": motion.Focus = Text(ref reader, "focus", problems); break;
                case "pace": motion.Pace = Number(ref reader, "pace", problems); break;
                case "steps": motion.Steps = Number(ref reader, "steps", problems); break;
                case "color": motion.Color = Text(ref reader, "color", problems); break;
                case "secondary": motion.Secondary = Text(ref reader, "secondary", problems); break;
                case "highlight": motion.Highlight = Text(ref reader, "highlight", problems); break;
                case "spring": motion.Spring = Text(ref reader, "spring", problems); break;
                case "particlems": motion.ParticleMs = Number(ref reader, "particleMs", problems); break;
                case "slicems": motion.SliceMs = Number(ref reader, "sliceMs", problems); break;
                case "scanms": motion.ScanMs = Number(ref reader, "scanMs", problems); break;
                case "splashms": motion.SplashMs = Number(ref reader, "splashMs", problems); break;
                default: reader.Skip(); break;
            }
        }
        return motion;
    }

    private static PanelThemeAmbient? Ambient(ref Utf8JsonReader reader, List<string> problems)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            problems.Add(Wrong("ambient", Raw(ref reader), Loc.T("对象", "an object")));
            return null;
        }
        var ambient = new PanelThemeAmbient();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            switch (name.ToLowerInvariant())
            {
                case "breathe": ambient.Breathe = Number(ref reader, "ambient.breathe", problems); break;
                case "breathedepth": ambient.BreatheDepth = Number(ref reader, "ambient.breatheDepth", problems); break;
                case "drift": ambient.Drift = Number(ref reader, "ambient.drift", problems); break;
                case "sweep": ambient.Sweep = Number(ref reader, "ambient.sweep", problems); break;
                case "sweepopacity": ambient.SweepOpacity = Number(ref reader, "ambient.sweepOpacity", problems); break;
                case "flicker": ambient.Flicker = Number(ref reader, "ambient.flicker", problems); break;
                case "flickerdepth": ambient.FlickerDepth = Number(ref reader, "ambient.flickerDepth", problems); break;
                default: reader.Skip(); break;
            }
        }
        return ambient;
    }

    private static string? Text(ref Utf8JsonReader reader, string field, List<string> problems)
    {
        if (reader.TokenType == JsonTokenType.String) return reader.GetString();
        if (reader.TokenType != JsonTokenType.Null) problems.Add(Wrong(field, Raw(ref reader), Loc.T("文本", "text")));
        return null;
    }

    private static double? Number(ref Utf8JsonReader reader, string field, List<string> problems)
    {
        // An overflowing JSON number can parse as infinity, which a draft cannot serialize.
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double value) && double.IsFinite(value)) return value;
        if (reader.TokenType != JsonTokenType.Null) problems.Add(Wrong(field, Raw(ref reader), Loc.T("有限数值", "a finite number")));
        return null;
    }

    private static string Wrong(string field, string raw, string kind)
        => Loc.T($"动效项“{field}”的值 {raw} 不是{kind}，已忽略", $"The motion value \"{field}\" is {raw}, not {kind}; it is ignored");

    // The value as written, shortened; reading it moves the reader to the value's end.
    private static string Raw(ref Utf8JsonReader reader)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        string raw = value.RootElement.GetRawText();
        return raw.Length > 40 ? raw[..40] + "…" : raw;
    }

    // Every member the reader knows, in the template's order; values left out stay out.
    public override void Write(Utf8JsonWriter writer, PanelThemeMotion value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Ambient is { } a)
        {
            writer.WriteStartObject("ambient");
            Num("breathe", a.Breathe); Num("breatheDepth", a.BreatheDepth); Num("drift", a.Drift); Num("sweep", a.Sweep);
            Num("sweepOpacity", a.SweepOpacity); Num("flicker", a.Flicker); Num("flickerDepth", a.FlickerDepth);
            writer.WriteEndObject();
        }
        Str("hover", value.Hover); Num("hoverStrength", value.HoverStrength); Str("press", value.Press); Num("pressStrength", value.PressStrength);
        Num("trail", value.Trail); Str("particles", value.Particles); Str("focus", value.Focus); Num("pace", value.Pace); Num("steps", value.Steps);
        Str("spring", value.Spring); Num("particleMs", value.ParticleMs); Num("sliceMs", value.SliceMs); Num("scanMs", value.ScanMs); Num("splashMs", value.SplashMs);
        Str("color", value.Color); Str("secondary", value.Secondary); Str("highlight", value.Highlight);
        writer.WriteEndObject();

        void Str(string name, string? text) { if (text is not null) writer.WriteString(name, text); }
        void Num(string name, double? number) { if (number is { } n) writer.WriteNumber(name, n); }
    }
}

public static partial class PanelThemes
{
    // What a usable file has wrong that is left out rather than refused, for the settings page: the motion values of each look
    // (day, night and dusk), each falling back on its own to the base's (the night and dusk looks to the day's).
    public static IReadOnlyList<string> Warnings(PanelThemeFile file)
    {
        var warnings = new List<string>();
        void Look(PanelThemeFile? look, string prefix)
        {
            if (look?.Motion is not { } motion) return;
            warnings.AddRange(motion.Problems.Select(problem => prefix + problem));
            foreach (var (field, value) in new[] { ("hover", motion.Hover), ("press", motion.Press), ("focus", motion.Focus), ("particles", motion.Particles), ("spring", motion.Spring) })
                if (!MotionStyles.Known(field, value))
                {
                    string names = string.Join(Loc.T("、", ", "), MotionStyles.Names(field) ?? []);
                    warnings.Add(prefix + Loc.T($"未知的动效样式 {field}“{value}”（可用：{names}），已忽略", $"Unknown {field} style \"{value}\" (use {names}); it is ignored"));
                }
        }
        Look(file, "");
        Look(file.Night, Loc.T("夜间外观：", "Night look: "));
        Look(file.Dusk, Loc.T("黄昏外观：", "Dusk look: "));
        return warnings;
    }

    // The base chain's motion sections, merged from the dark theme up and held to MotionSafety.
    private static ThemeMotion MotionValues(IEnumerable<PanelThemeFile> chain)
    {
        var m = ThemeMotion.Default;
        var a = m.Ambient;
        foreach (var layer in chain)
        {
            if (layer.Motion is not { } motion) continue;
            if (motion.Ambient is { } ambient)
                a = new AmbientMotion(
                    MotionSafety.Period(ambient.Breathe, MotionSafety.BreatheMin, MotionSafety.BreatheMax, a.Breathe),
                    MotionSafety.Amount(ambient.BreatheDepth, MotionSafety.BreatheDepthMax, a.BreatheDepth),
                    MotionSafety.Period(ambient.Drift, MotionSafety.DriftMin, MotionSafety.DriftMax, a.Drift),
                    MotionSafety.Period(ambient.Sweep, MotionSafety.SweepMin, MotionSafety.SweepMax, a.Sweep),
                    MotionSafety.Amount(ambient.SweepOpacity, MotionSafety.SweepOpacityMax, a.SweepOpacity),
                    MotionSafety.Period(ambient.Flicker, MotionSafety.FlickerMin, MotionSafety.FlickerMax, a.Flicker),
                    MotionSafety.Amount(ambient.FlickerDepth, MotionSafety.FlickerDepthMax, a.FlickerDepth));
            m = m with
            {
                Hover = MotionStyles.Hover(motion.Hover, m.Hover),
                HoverStrength = MotionSafety.Amount(motion.HoverStrength, MotionSafety.HoverMax, m.HoverStrength),
                Press = MotionStyles.Press(motion.Press, m.Press),
                PressStrength = MotionSafety.Amount(motion.PressStrength, MotionSafety.PressMax, m.PressStrength),
                ParticleStrength = MotionSafety.Amount(motion.Trail, MotionSafety.TrailMax, m.ParticleStrength),
                Particles = MotionStyles.Particles(motion.Particles, m.Particles),
                Focus = MotionStyles.Focus(motion.Focus, m.Focus),
                Pace = motion.Pace is { } pace && double.IsFinite(pace) ? Math.Clamp(pace, MotionSafety.PaceMin, MotionSafety.PaceMax) : m.Pace,
                Steps = MotionSafety.Steps(motion.Steps is { } steps && double.IsFinite(steps) ? (int)Math.Round(Math.Clamp(steps, -1, 99)) : null, m.Steps),
                Color = motion.Color is { Length: > 0 } color ? color.Trim() : m.Color,
                Secondary = motion.Secondary is { Length: > 0 } secondary ? secondary.Trim() : m.Secondary,
                Highlight = motion.Highlight is { Length: > 0 } highlight ? highlight.Trim() : m.Highlight,
                Spring = MotionStyles.Spring(motion.Spring, m.Spring),
                ParticleMs = MotionSafety.Milliseconds(motion.ParticleMs, MotionSafety.ParticleMsMin, MotionSafety.ParticleMsMax, m.ParticleMs),
                SliceMs = MotionSafety.Milliseconds(motion.SliceMs, MotionSafety.SliceMsMin, MotionSafety.SliceMsMax, m.SliceMs),
                ScanMs = MotionSafety.Milliseconds(motion.ScanMs, MotionSafety.ScanMsMin, MotionSafety.ScanMsMax, m.ScanMs),
                SplashMs = MotionSafety.Milliseconds(motion.SplashMs, MotionSafety.SplashMsMin, MotionSafety.SplashMsMax, m.SplashMs)
            };
        }
        return m with { Ambient = a };
    }
}
