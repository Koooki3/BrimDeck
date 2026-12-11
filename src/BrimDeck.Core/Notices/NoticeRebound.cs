namespace BrimDeck.Core.Notices;

// The rebound ("回弹") of a notice on the island: the island's width moves on a damped spring (NoticeSpring), as the
// industry's size changes do (Apple's springs of a duration and a bounce, Material's spatial springs): it sets off on the
// first frame, never stops on the way, and a change that comes while it moves carries its speed on. Before it heads for the
// new width it gives way the other way, symmetrically: narrower before it grows, wider before it narrows (Anticipation), by
// starting with a speed the other way rather than by a stop at a pinched width. Its overshoot past the new width is capped,
// and dropped when too small to read as a bounce.
public static class NoticeRebound
{
    // Entering: the spring to the notice's width (Apple's duration and bounce).
    public const double EnterSeconds = 0.45;
    public const double EnterBounce = 0.25;
    // Entering narrower than the island: a tighter spring that overshoots less, since the notice's words wait for it to come to
    // rest (ContentFadeInStart): with the entering spring the island stood empty for some 0.4 s, going past and coming back.
    public const double ShrinkSeconds = 0.36;
    public const double ShrinkBounce = 0.15;
    // Leaving: the spring back to the island's own width.
    public const double ReturnSeconds = 0.45;
    public const double ReturnBounce = 0.2;
    // A notice updated in place glides to its new width, without giving way first.
    public const double GlideSeconds = 0.35;
    public const double GlideBounce = 0.15;

    // A notice that stays shakes now and then (a few swings to either side, less each time, ending where it was), as far as
    // ShakeDip at most, over ShakeSeconds.
    public const double ShakeSeconds = 0.42;
    public const double ShakeDip = 3.0;
    public static readonly double[] ShakeSwings = [-1, 1, -.75, .5, -.25, 0];

    // Where the shake is at p (0 to 1 of ShakeSeconds), as a share of its reach: from one swing to the next on a sine ease.
    public static double ShakeAt(double p)
    {
        if (!(p > 0)) return 0;
        if (p >= 1) return ShakeSwings[^1];
        double at = p * ShakeSwings.Length;
        int i = (int)at;
        double from = i == 0 ? 0 : ShakeSwings[i - 1], to = ShakeSwings[i];
        return from + (to - from) * (1 - Math.Cos(Math.PI * (at - i))) / 2;
    }

    public const double GlowDelay = 0.12;
    // The words of a notice wider than the island fade in as it grows; of a narrower one only once it has come to rest, so
    // that they never move with it nor show cut by its ends while it springs back from its overshoot.
    public const double ContentFadeInStart = 0.10;
    public const double ContentFadeInDuration = 0.17;
    public const double ExitFadeSeconds = 0.14;
    // The island's own content (a picture of it) fades in while the island springs back.
    public const double ReturnFadeInStart = 0.12;
    public const double ReturnFadeInDuration = 0.17;

    // How far the island gives way first: 14 percent of its width, MaxShrinkDip at most, half the change at most.
    public const double ShrinkRatio = 0.86;
    public const double MaxShrinkDip = 26.0;
    public const double MinShrinkBase = 32.0;
    public const double MaxEnterOvershootDip = 16.0;
    public const double MaxShrinkOvershootDip = 10.0;
    public const double MaxReturnOvershootDip = 10.0;
    public const double MaxUpdateOvershootDip = 9.0;
    // A spring that would overshoot by less than this lands without overshooting: a few pixels out and back, a pixel a frame in
    // the spring's slow tail, read as the island trembling as it came to rest.
    public const double MinOvershootDip = 6.0;
    // A spring without overshoot is quicker than one with: critically damped, it nears its width more slowly.
    public const double SettleSeconds = 0.3;
    // The widest the spring may reach over the notice's width, which the window leaves room for.
    public const double MaxPeakRoomFactor = 1.12;
    // The widest a notice grows, as a share of the monitor's width.
    public const double MostOfScreen = 0.75;
    // Below this speed (DIPs a second) the island counts as at rest: it gives way before it moves.
    public const double RestSpeed = 60;

    public static double TargetWidth(double contentWidth, double minWidth, double maxWidth, double restWidth)
        => maxWidth < minWidth ? Math.Max(1, restWidth) : Math.Clamp(contentWidth, minWidth, maxWidth);

    // How far the island gives way before it heads from `from` to `to`.
    public static double Anticipation(double from, double to, double scale)
    {
        double s = Math.Max(0.5, scale);
        double reach = Math.Min(Math.Min(from * (1 - ShrinkRatio), MaxShrinkDip * s), Math.Abs(to - from) / 2);
        if (to > from) reach = Math.Min(reach, Math.Max(0, from - MinShrinkBase * s));
        return Math.Max(0, reach);
    }

    public static NoticeSpring Enter(double from, double to, double velocity, double scale)
        => to < from
            ? Spring(from, to, velocity, ShrinkSeconds, ShrinkBounce, MaxShrinkOvershootDip, scale, giveWay: true)
            : Spring(from, to, velocity, EnterSeconds, EnterBounce, MaxEnterOvershootDip, scale, giveWay: true);

    public static NoticeSpring Return(double from, double to, double velocity, double scale)
        => Spring(from, to, velocity, ReturnSeconds, ReturnBounce, MaxReturnOvershootDip, scale, giveWay: true);

    public static NoticeSpring Glide(double from, double to, double velocity, double scale)
        => Spring(from, to, velocity, GlideSeconds, GlideBounce, MaxUpdateOvershootDip, scale, giveWay: false);

    // The spring from `from` to `to`. At rest it starts the other way, fast enough to give way by Anticipation; moving, it carries
    // the speed it has on. Its overshoot is eased under maxOverDip (NoticeSpring.Clip) rather than damped away: raising the
    // damping until it overshot little enough came back from the overshoot late and slowly, a pixel at a time. A spring that would
    // overshoot by less than MinOvershootDip is made critical (no overshoot) and quicker, SettleSeconds.
    public static NoticeSpring Spring(double from, double to, double velocity, double seconds, double bounce, double maxOverDip, double scale, bool giveWay)
    {
        double s = Math.Max(0.5, scale);
        bool atRest = Math.Abs(velocity) < RestSpeed * s;
        double give = giveWay && atRest ? Anticipation(from, to, scale) : 0, clip = maxOverDip * s;
        NoticeSpring Make(double omega, double zeta)
        {
            if (give <= 0) return new(from, to, atRest ? 0 : velocity, omega, zeta, clip);
            double dir = Math.Sign(to - from), lo = 0, hi = 50000;
            for (int i = 0; i < 30; i++)
            {
                double mid = (lo + hi) / 2;
                if (new NoticeSpring(from, to, -dir * mid, omega, zeta, clip).GiveWay() < give) lo = mid; else hi = mid;
            }
            return new(from, to, -dir * lo, omega, zeta, clip);
        }
        var spring = Make(2 * Math.PI / seconds, Math.Clamp(1 - bounce, 0.05, 1));
        if (spring.Overshoot() < MinOvershootDip * s) spring = Make(2 * Math.PI / SettleSeconds, 1);
        return spring;
    }
}

// A damped spring (mass 1) that carries a width from From to To: Omega is its natural frequency (2π over Apple's duration),
// Zeta its damping ratio (1 less Apple's bounce; 1 is critical, no overshoot), Velocity its speed at the start (DIPs a second).
// Past To it goes Clip at most: the overshoot is eased under it (Clip times the tanh of the overshoot over Clip), as steep as
// the spring where it passes To, so that it slows into the cap instead of stopping against it.
public readonly record struct NoticeSpring(double From, double To, double Velocity, double Omega, double Zeta, double Clip = double.PositiveInfinity)
{
    private const double Step = 1 / 240.0, Horizon = 2;

    // The width and its speed t seconds in.
    public (double Width, double Speed) At(double t)
    {
        if (t <= 0) return (From, Velocity);
        double y0 = From - To, v0 = Velocity, w = Omega;
        if (Zeta >= 1)
        {
            double e = Math.Exp(-w * t), b = v0 + w * y0;
            return Clipped(e * (y0 + b * t), e * (b - w * (y0 + b * t)));
        }
        double wd = w * Math.Sqrt(1 - Zeta * Zeta), decay = Math.Exp(-Zeta * w * t), c = (v0 + Zeta * w * y0) / wd;
        double cos = Math.Cos(wd * t), sin = Math.Sin(wd * t);
        double y = decay * (y0 * cos + c * sin);
        double dy = decay * ((c * wd - Zeta * w * y0) * cos - (y0 * wd + Zeta * w * c) * sin);
        return Clipped(y, dy);
    }

    private (double Width, double Speed) Clipped(double y, double dy)
    {
        double over = Direction * y;
        if (!(over > 0) || double.IsInfinity(Clip) || Clip <= 0) return (To + y, dy);
        double th = Math.Tanh(over / Clip);
        return (To + Direction * Clip * th, dy * (1 - th * th));
    }

    private double Direction => Math.Sign(To - From);

    // How far it first goes the other way, past From.
    public double GiveWay()
    {
        double most = 0;
        for (double t = Step; t < Horizon; t += Step)
        {
            var (x, v) = At(t);
            most = Math.Max(most, -Direction * (x - From));
            if (Direction * v > 0 && Direction * (x - From) > 0) break;
        }
        return most;
    }

    // How far it goes past To.
    public double Overshoot()
    {
        double most = 0;
        for (double t = Step; t < Horizon; t += Step) most = Math.Max(most, Direction * (At(t).Width - To));
        return most;
    }

    // The widest and the narrowest it goes.
    public (double Least, double Most) Range()
    {
        double least = Math.Min(From, To), most = Math.Max(From, To);
        for (double t = Step; t < Horizon; t += Step) { double x = At(t).Width; least = Math.Min(least, x); most = Math.Max(most, x); }
        return (least, most);
    }

    // When it has come to rest: from then on within `within` of To. Horizon at most.
    public double Settles(double within)
    {
        double last = 0;
        for (double t = Step; t < Horizon; t += Step)
        {
            var (x, v) = At(t);
            if (Math.Abs(x - To) > within || Math.Abs(v) > within * Omega) last = t;
        }
        return Math.Min(Horizon, last + Step);
    }
}
