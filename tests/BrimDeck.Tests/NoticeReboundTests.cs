using BrimDeck.Core.Notices;

// The rebound's widths (NoticeRebound): a damped spring that gives way first, the other way from where it goes, symmetrically,
// carries a speed on when it is interrupted, and overshoots within its caps.
internal static class NoticeReboundTests
{
    public static void Run(Action<string, bool> check)
    {
        check("Rebound: TargetWidth clamps inside bounds and falls back when max < min",
            Math.Abs(NoticeRebound.TargetWidth(50, 90, 400, 140) - 90) < 1e-6
            && Math.Abs(NoticeRebound.TargetWidth(600, 90, 400, 140) - 400) < 1e-6
            && Math.Abs(NoticeRebound.TargetWidth(250, 90, 400, 140) - 250) < 1e-6
            && Math.Abs(NoticeRebound.TargetWidth(250, 200, 150, 140) - 140) < 1e-6);

        check("Rebound: it gives way by 14 percent, MaxShrinkDip and half the change at most",
            Math.Abs(NoticeRebound.Anticipation(150, 300, 1) - 21) < 1e-6
            && Math.Abs(NoticeRebound.Anticipation(600, 300, 1) - 26) < 1e-6
            && Math.Abs(NoticeRebound.Anticipation(600, 620, 1) - 10) < 1e-6
            && NoticeRebound.Anticipation(30, 300, 1.5) == 0);

        var grow = NoticeRebound.Enter(300, 600, 0, 1);
        var shrink = NoticeRebound.Enter(600, 300, 0, 1);
        check("Rebound: symmetric, narrower before it grows and wider before it narrows, setting off at once",
            Math.Abs(grow.Range().Least - (300 - 26)) < 1 && grow.Velocity < -100
            && Math.Abs(shrink.Range().Most - (600 + 26)) < 1 && shrink.Velocity > 100);

        static bool Lands(NoticeSpring s) { var (x, v) = s.At(s.Settles(.5)); return Math.Abs(x - s.To) <= .5 && Math.Abs(v) <= .5 * s.Omega; }
        check("Rebound: every spring comes to rest at its width",
            Lands(grow) && Lands(shrink) && Lands(NoticeRebound.Return(700, 300, 0, 1.25)) && Lands(NoticeRebound.Glide(300, 420, 0, 1)));

        var wide = NoticeRebound.Enter(300, 1300, 0, 1);
        var back = NoticeRebound.Return(1300, 300, 0, 1);
        var near = NoticeRebound.Enter(300, 330, 0, 1);
        check("Rebound: the overshoot stays within its cap and is left out when too small to read as a bounce",
            wide.Overshoot() <= NoticeRebound.MaxEnterOvershootDip + .5 && wide.Overshoot() >= NoticeRebound.MinOvershootDip
            && back.Overshoot() <= NoticeRebound.MaxReturnOvershootDip + .5
            && near.Overshoot() < .5 && near.Zeta == 1);
        check("Rebound: a capped overshoot keeps the bounce's damping and comes back promptly, not a pixel at a time",
            Math.Abs(wide.Zeta - (1 - NoticeRebound.EnterBounce)) < 1e-9 && wide.Settles(.5) < .9);
        var narrower = NoticeRebound.Enter(1087, 254, 0, 1.25);
        check("Rebound: a notice narrower than the island comes to rest soon, its words waiting for it no more than a moment",
            narrower.Settles(1.2) < .6 && narrower.Overshoot() <= NoticeRebound.MaxShrinkOvershootDip * 1.25 + .5);

        var carried = NoticeRebound.Enter(500, 300, -800, 1);
        check("Rebound: a spring that interrupts a moving one carries its speed on and does not give way",
            carried.Velocity == -800 && carried.Range().Most <= 500 + 1e-6 && Lands(carried));

        var shake = Enumerable.Range(0, 121).Select(i => NoticeRebound.ShakeAt(i / 120.0)).ToArray();
        check("Rebound: the shake starts and ends in place, reaches its swings and never goes past them",
            shake[0] == 0 && shake[^1] == 0 && Math.Abs(NoticeRebound.ShakeAt(1.0 / 6) + 1) < 1e-9 && Math.Abs(NoticeRebound.ShakeAt(2.0 / 6) - 1) < 1e-9
            && shake.All(x => Math.Abs(x) <= 1 + 1e-9));
    }
}
