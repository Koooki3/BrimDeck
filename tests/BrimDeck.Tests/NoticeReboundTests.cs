using BrimDeck.Core.Notices;

// The rebound's widths (NoticeRebound): the island plays them with WPF's animations, whose ease out of the pinch is BackEase,
// the curve BackEaseOut follows, so the overshoot capped here is the one that plays.
internal static class NoticeReboundTests
{
    public static void Run(Action<string, bool> check)
    {
        check("Rebound: ContractWidth enforces 0.86 ratio, MaxShrinkDip cap, and 32*scale floor",
            Math.Abs(NoticeRebound.ContractWidth(150, 300, 1) - 129) < 1e-6
            && Math.Abs(NoticeRebound.ContractWidth(240, 300, 1) - 214) < 1e-6
            && Math.Abs(NoticeRebound.ContractWidth(35, 30, 1.5) - 48) < 1e-6);

        check("Rebound: TargetWidth clamps inside bounds and falls back when max < min",
            Math.Abs(NoticeRebound.TargetWidth(50, 90, 400, 140) - 90) < 1e-6
            && Math.Abs(NoticeRebound.TargetWidth(600, 90, 400, 140) - 400) < 1e-6
            && Math.Abs(NoticeRebound.TargetWidth(250, 90, 400, 140) - 250) < 1e-6
            && Math.Abs(NoticeRebound.TargetWidth(250, 200, 150, 140) - 140) < 1e-6);

        double pinched = NoticeRebound.ContractWidth(140, 280, 1);
        double peakWide = NoticeRebound.PeakOvershoot(pinched, 280);
        double peakFromWide = NoticeRebound.PeakOvershoot(140, 110);
        double backMid = NoticeRebound.BackEaseOut(0.6);
        // WPF's BackEase, EaseOut: 1 - f(1 - p), f(t) = t³ - t·a·sin(πt).
        static double Wpf(double p, double a) { double t = 1 - p; return 1 - (t * t * t - t * a * Math.Sin(Math.PI * t)); }
        check("Rebound: BackEaseOut is WPF's BackEase out, hits its ends, and overshoots only when springing wider",
            Enumerable.Range(0, 21).All(i => Math.Abs(NoticeRebound.BackEaseOut(i / 20.0, .34) - Wpf(i / 20.0, .34)) < 1e-12)
            && Math.Abs(NoticeRebound.BackEaseOut(0) - 0) < 1e-9
            && Math.Abs(NoticeRebound.BackEaseOut(1) - 1) < 1e-9
            && backMid > 1.05 && backMid < 1.12
            && peakWide > 280
            && Math.Abs(peakFromWide - 140) < 1e-6);

        double enterOver = NoticeRebound.PeakOvershoot(130, 400, NoticeRebound.EnterAmplitude(130, 400, 1)) - 400;
        double returnOver = NoticeRebound.PeakOvershoot(103, 300, NoticeRebound.ReturnAmplitude(103, 300, 1)) - 300;
        double glideOver = NoticeRebound.PeakOvershoot(120, 420, NoticeRebound.GlideAmplitude(120, 420, 1)) - 420;
        double scaledOver = NoticeRebound.PeakOvershoot(130, 600, NoticeRebound.EnterAmplitude(130, 600, 1.5)) - 600;
        check("Rebound: the overshoots of the entrance, the return and a glide stay within their DIPs at the display's scale",
            enterOver > 12 && enterOver <= NoticeRebound.MaxEnterOvershootDip + 0.05
            && returnOver > 4 && returnOver <= NoticeRebound.MaxReturnOvershootDip + 0.05
            && glideOver > 0 && glideOver <= NoticeRebound.MaxUpdateOvershootDip + 0.05
            && scaledOver > NoticeRebound.MaxEnterOvershootDip && scaledOver <= NoticeRebound.MaxEnterOvershootDip * 1.5 + 0.05
            && NoticeRebound.EnterAmplitude(200, 210, 1) == 0
            && NoticeRebound.PeakOvershoot(474, 551, NoticeRebound.EnterAmplitude(474, 551, 1.25)) == 551
            && NoticeRebound.EnterAmplitude(200, 300, 1) == NoticeRebound.BackAmplitude);

        var shake = Enumerable.Range(0, 121).Select(i => NoticeRebound.ShakeAt(i / 120.0)).ToArray();
        check("Rebound: the shake starts and ends in place, reaches its swings and never goes past them",
            shake[0] == 0 && shake[^1] == 0 && Math.Abs(NoticeRebound.ShakeAt(1.0 / 6) + 1) < 1e-9 && Math.Abs(NoticeRebound.ShakeAt(2.0 / 6) - 1) < 1e-9
            && shake.All(x => Math.Abs(x) <= 1 + 1e-9));
    }
}
