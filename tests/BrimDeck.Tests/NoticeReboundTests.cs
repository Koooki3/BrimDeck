using BrimDeck.Core.Notices;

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
        check("Rebound: BackEaseOut hits endpoints and overshoots gently only when rebounding above start",
            Math.Abs(NoticeRebound.BackEaseOut(0) - 0) < 1e-9
            && Math.Abs(NoticeRebound.BackEaseOut(1) - 1) < 1e-9
            && backMid > 1.05 && backMid < 1.12
            && peakWide > 280
            && Math.Abs(peakFromWide - 140) < 1e-6);

        double enterOver = NoticeRebound.PeakOvershoot(130, 400, NoticeRebound.EnterAmplitude(130, 400, 1)) - 400;
        double returnOver = NoticeRebound.PeakOvershoot(103, 300, NoticeRebound.ReturnAmplitude(103, 300, 1)) - 300;
        check("Rebound: Enter and small-to-wide status bar return overshoots are DIP-capped",
            enterOver > 12 && enterOver <= NoticeRebound.MaxEnterOvershootDip + 0.05
            && returnOver > 4 && returnOver <= NoticeRebound.MaxReturnOvershootDip + 0.05);

        double enterMidRebound = NoticeRebound.WidthAt(NoticeRebound.ContractSeconds + NoticeRebound.ReboundSeconds * 0.6, 140, pinched, 280, returning: false);
        double exitPinched = NoticeRebound.ContractWidth(280, 140, 1);
        check("Rebound: WidthAt traces enter and return endpoints, pinch minimum, and capped overshoot",
            Math.Abs(NoticeRebound.WidthAt(0, 140, pinched, 280, returning: false) - 140) < 1e-6
            && Math.Abs(NoticeRebound.WidthAt(NoticeRebound.ContractSeconds, 140, pinched, 280, returning: false) - pinched) < 1e-6
            && enterMidRebound > 280 && enterMidRebound <= 280 + NoticeRebound.MaxEnterOvershootDip + 0.05
            && Math.Abs(NoticeRebound.WidthAt(NoticeRebound.EnterTotal, 140, pinched, 280, returning: false) - 280) < 1e-6
            && Math.Abs(NoticeRebound.WidthAt(0, 280, exitPinched, 140, returning: true) - 280) < 1e-6
            && Math.Abs(NoticeRebound.WidthAt(NoticeRebound.ReturnContractSeconds, 280, exitPinched, 140, returning: true) - exitPinched) < 1e-6
            && Math.Abs(NoticeRebound.WidthAt(NoticeRebound.ExitTotal, 280, exitPinched, 140, returning: true) - 140) < 1e-6);

        check("Rebound: GlideWidthAt, ContentOpacityAt, ReturnContentOpacityAt, and GlowTimeAt follow tuned pacing",
            Math.Abs(NoticeRebound.GlideWidthAt(0, 180, 260) - 180) < 1e-6
            && Math.Abs(NoticeRebound.GlideWidthAt(NoticeRebound.UpdateGlideSeconds, 180, 260) - 260) < 1e-6
            && NoticeRebound.ContentOpacityAt(0.10, returning: false) == 0
            && NoticeRebound.ContentOpacityAt(0.28, returning: false) > 0 && NoticeRebound.ContentOpacityAt(0.28, returning: false) < 1
            && NoticeRebound.ContentOpacityAt(NoticeRebound.ContentFadeInStart + NoticeRebound.ContentFadeInDuration, returning: false) == 1
            && NoticeRebound.ContentOpacityAt(0, returning: true) == 1
            && NoticeRebound.ContentOpacityAt(NoticeRebound.ExitFadeSeconds, returning: true) == 0
            && NoticeRebound.ReturnContentOpacityAt(0.17) == 0
            && NoticeRebound.ReturnContentOpacityAt(0.26) > 0 && NoticeRebound.ReturnContentOpacityAt(0.26) < 1
            && NoticeRebound.ReturnContentOpacityAt(NoticeRebound.ReturnFadeInStart + NoticeRebound.ReturnFadeInDuration) == 1
            && NoticeRebound.GlowTimeAt(0.05) == 0
            && Math.Abs(NoticeRebound.GlowTimeAt(0.20) - (0.20 - NoticeRebound.GlowDelay)) < 1e-9);
    }
}
