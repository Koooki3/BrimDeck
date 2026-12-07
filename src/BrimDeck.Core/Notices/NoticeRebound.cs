namespace BrimDeck.Core.Notices;

// Deterministic timing, width clamping, and spring curves for Rebound ("回弹") notices.
public static class NoticeRebound
{
    public const double ContractSeconds = 0.20;
    public const double ReboundSeconds = 0.46;
    public const double EnterTotal = ContractSeconds + ReboundSeconds;

    public const double ReturnContractSeconds = 0.17;
    public const double ReturnReboundSeconds = 0.43;
    public const double ExitTotal = ReturnContractSeconds + ReturnReboundSeconds;

    public const double UpdateGlideSeconds = 0.32;
    public const double GlowDelay = 0.16;
    public const double ContentFadeInStart = 0.21;
    public const double ContentFadeInDuration = 0.17;
    public const double ExitFadeSeconds = 0.14;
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
    public const double MaxPeakRoomFactor = 1.12;
    public const double MinShrinkBase = 32.0;
    public const double DefaultMaxBase = 460.0;

    public static double ContractWidth(double fromWidth, double targetWidth, double scale)
    {
        double safeScale = Math.Max(0.5, scale);
        double baseWidth = Math.Min(fromWidth, targetWidth);
        double shrink = Math.Min(baseWidth * (1 - ShrinkRatio), MaxShrinkDip * safeScale);
        return Math.Max(MinShrinkBase * safeScale, baseWidth - shrink);
    }

    public static double TargetWidth(double contentWidth, double minWidth, double maxWidth, double restWidth)
        => maxWidth < minWidth ? Math.Max(1, restWidth) : Math.Clamp(contentWidth, minWidth, maxWidth);

    public static double BackEaseOut(double p, double amplitude = BackAmplitude)
    {
        double u = 1 - Math.Clamp(p, 0, 1);
        return 1 - (u * u * u - u * amplitude * Math.Sin(u * Math.PI));
    }

    public static double CubicInOut(double p)
    {
        p = Math.Clamp(p, 0, 1);
        return p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;
    }

    public static double PeakOvershoot(double pinchedWidth, double targetWidth, double amplitude = BackAmplitude)
    {
        double peak = Math.Max(pinchedWidth, targetWidth);
        if (targetWidth <= pinchedWidth || amplitude <= 0) return peak;
        for (int i = 1; i < 200; i++)
            peak = Math.Max(peak, pinchedWidth + (targetWidth - pinchedWidth) * BackEaseOut(i / 200.0, amplitude));
        return peak;
    }

    public static double EffectiveAmplitude(double fromWidth, double toWidth, double baseAmplitude, double maxOvershootDip, double scale = 1)
    {
        double delta = toWidth - fromWidth;
        if (delta <= 0 || baseAmplitude <= 0) return baseAmplitude;
        double cap = maxOvershootDip * Math.Max(0.5, scale);
        if (cap <= 0) return 0;
        if (PeakOvershoot(fromWidth, toWidth, baseAmplitude) - toWidth <= cap) return baseAmplitude;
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

    public static double WidthAt(double t, double fromWidth, double pinchedWidth, double toWidth, bool returning, double scale = 1)
    {
        double contract = returning ? ReturnContractSeconds : ContractSeconds;
        double rebound = returning ? ReturnReboundSeconds : ReboundSeconds;
        if (t <= 0) return Math.Max(1, fromWidth);
        if (t < contract) return Math.Max(1, fromWidth + (pinchedWidth - fromWidth) * CubicInOut(t / contract));
        if (t < contract + rebound)
        {
            double amp = returning ? ReturnAmplitude(pinchedWidth, toWidth, scale) : EnterAmplitude(pinchedWidth, toWidth, scale);
            return Math.Max(1, pinchedWidth + (toWidth - pinchedWidth) * BackEaseOut((t - contract) / rebound, amp));
        }
        return Math.Max(1, toWidth);
    }

    public static double GlideWidthAt(double t, double fromWidth, double toWidth, double scale = 1)
    {
        if (t <= 0) return Math.Max(1, fromWidth);
        if (t >= UpdateGlideSeconds) return Math.Max(1, toWidth);
        double amp = GlideAmplitude(fromWidth, toWidth, scale);
        return Math.Max(1, fromWidth + (toWidth - fromWidth) * BackEaseOut(t / UpdateGlideSeconds, amp));
    }

    public static double ContentOpacityAt(double t, bool returning)
    {
        if (!returning)
        {
            if (t <= ContentFadeInStart) return 0;
            if (t >= ContentFadeInStart + ContentFadeInDuration) return 1;
            double p = (t - ContentFadeInStart) / ContentFadeInDuration;
            return 1 - Math.Pow(1 - p, 3);
        }
        if (t <= 0) return 1;
        if (t >= ExitFadeSeconds) return 0;
        return 1 - CubicInOut(t / ExitFadeSeconds);
    }

    public static double ReturnContentOpacityAt(double t)
    {
        if (t <= ReturnFadeInStart) return 0;
        if (t >= ReturnFadeInStart + ReturnFadeInDuration) return 1;
        double p = (t - ReturnFadeInStart) / ReturnFadeInDuration;
        return 1 - Math.Pow(1 - p, 3);
    }

    public static double GlowTimeAt(double t) => Math.Max(0, t - GlowDelay);
}
