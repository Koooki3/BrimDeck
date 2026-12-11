namespace BrimDeck.Core.Notices;

// The rebound ("回弹") of a notice on the island: its timing, how far the island pinches in before it springs to the notice's
// width, and how far that spring may overshoot. The island plays it with WPF's own animations (IslandNotice.Rebound.cs): a cubic
// ease into the pinch, then BackEase out to the width. PeakOvershoot works out that ease's widest point to keep the overshoot
// within a few DIPs and to make the window wide enough for it.
public static class NoticeRebound
{
    // Entering: the pinch, then the spring to the notice's width.
    public const double ContractSeconds = 0.20;
    public const double ReboundSeconds = 0.46;
    public const double EnterTotal = ContractSeconds + ReboundSeconds;

    // Leaving: the pinch, then the spring back to the island's own width.
    public const double ReturnContractSeconds = 0.17;
    public const double ReturnReboundSeconds = 0.43;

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

    // A notice updated in place glides to its new width.
    public const double UpdateGlideSeconds = 0.32;
    public const double GlowDelay = 0.16;
    public const double ContentFadeInStart = 0.21;
    public const double ContentFadeInDuration = 0.17;
    public const double ExitFadeSeconds = 0.14;
    // The island's own content (a picture of it) fades in while the island springs back.
    public const double ReturnFadeInStart = 0.18;
    public const double ReturnFadeInDuration = 0.17;

    public const double BackAmplitude = 0.42;
    public const double ReturnBackAmplitude = 0.34;
    public const double UpdateAmplitude = 0.26;
    public const double ShrinkRatio = 0.86;
    public const double MaxShrinkDip = 26.0;
    public const double MaxEnterOvershootDip = 16.0;
    public const double MaxReturnOvershootDip = 7.0;
    public const double MaxUpdateOvershootDip = 9.0;
    // A spring that would overshoot by less than this lands without overshooting: a few pixels out and back, a pixel a frame in
    // the spring's slow tail, read as the island trembling as it came to rest.
    public const double MinOvershootDip = 8.0;
    // The widest the spring may reach over the notice's width, which the window leaves room for.
    public const double MaxPeakRoomFactor = 1.12;
    public const double MinShrinkBase = 32.0;
    // The widest a notice grows, as a share of the monitor's width.
    public const double MostOfScreen = 0.75;

    // The width the island pinches in to: the narrower of the two widths, less 14 percent, at most MaxShrinkDip less.
    public static double ContractWidth(double fromWidth, double targetWidth, double scale)
    {
        double safeScale = Math.Max(0.5, scale);
        double baseWidth = Math.Min(fromWidth, targetWidth);
        double shrink = Math.Min(baseWidth * (1 - ShrinkRatio), MaxShrinkDip * safeScale);
        return Math.Max(MinShrinkBase * safeScale, baseWidth - shrink);
    }

    public static double TargetWidth(double contentWidth, double minWidth, double maxWidth, double restWidth)
        => maxWidth < minWidth ? Math.Max(1, restWidth) : Math.Clamp(contentWidth, minWidth, maxWidth);

    // WPF's BackEase with EasingMode.EaseOut: 1 - f(1 - p), f(t) = t³ - t·amplitude·sin(πt).
    public static double BackEaseOut(double p, double amplitude = BackAmplitude)
    {
        double u = 1 - Math.Clamp(p, 0, 1);
        return 1 - (u * u * u - u * amplitude * Math.Sin(u * Math.PI));
    }

    // The widest the spring from pinchedWidth to targetWidth reaches.
    public static double PeakOvershoot(double pinchedWidth, double targetWidth, double amplitude = BackAmplitude)
    {
        double peak = Math.Max(pinchedWidth, targetWidth);
        if (targetWidth <= pinchedWidth || amplitude <= 0) return peak;
        for (int i = 1; i < 200; i++)
            peak = Math.Max(peak, pinchedWidth + (targetWidth - pinchedWidth) * BackEaseOut(i / 200.0, amplitude));
        return peak;
    }

    // The amplitude at which the spring overshoots toWidth by at most maxOvershootDip (at the display's scale): baseAmplitude
    // when that already does; none when it would overshoot by less than MinOvershootDip.
    public static double EffectiveAmplitude(double fromWidth, double toWidth, double baseAmplitude, double maxOvershootDip, double scale = 1)
    {
        double delta = toWidth - fromWidth;
        if (delta <= 0 || baseAmplitude <= 0) return baseAmplitude;
        double cap = maxOvershootDip * Math.Max(0.5, scale);
        if (cap <= 0) return 0;
        double over = PeakOvershoot(fromWidth, toWidth, baseAmplitude) - toWidth;
        if (over < MinOvershootDip * Math.Max(0.5, scale)) return 0;
        if (over <= cap) return baseAmplitude;
        double lo = 0, hi = baseAmplitude;
        for (int i = 0; i < 16; i++)
        {
            double mid = (lo + hi) * 0.5;
            if (PeakOvershoot(fromWidth, toWidth, mid) - toWidth <= cap) lo = mid;
            else hi = mid;
        }
        return lo;
    }

    public static double EnterAmplitude(double pinchedWidth, double targetWidth, double scale = 1)
        => EffectiveAmplitude(pinchedWidth, targetWidth, BackAmplitude, MaxEnterOvershootDip, scale);

    public static double ReturnAmplitude(double pinchedWidth, double targetWidth, double scale = 1)
        => EffectiveAmplitude(pinchedWidth, targetWidth, ReturnBackAmplitude, MaxReturnOvershootDip, scale);

    public static double GlideAmplitude(double fromWidth, double toWidth, double scale = 1)
        => EffectiveAmplitude(fromWidth, toWidth, UpdateAmplitude, MaxUpdateOvershootDip, scale);
}
