using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// The rebound (NoticeEffect.Rebound and ReboundGlow): the island pinches in, then springs to the notice's width, and back
// again when the notice ends. It is drawn by retained elements (an IslandBorder and pictures of the backlight cut in three)
// that WPF's own animations resize, not by the layers the liquid redraws on every frame.
internal sealed partial class IslandNotice
{
    // The rebound's own elements: the island (an IslandBorder the width animations resize); its shadow; the backlight's shade,
    // glow and edge light as pictures cut in three (MakeSliceGrid), so that they stretch with it; the notice's content; and a
    // picture of the island's own content that fades in as the island springs back (_returnImage). The pictures are made once
    // (BakeSlice): BrimDeck draws in software (App: Direct3D9Block), where a blur on the moving island would be worked out again
    // on every frame. The shadow is the island's own kind (CompactShadowView, which stretches pictures made once as well), cast
    // as the island casts it (CopyFrom), so that nothing changes where the notice takes the island over or gives it back.
    private readonly Image _returnImage = new() { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, Stretch = Stretch.Fill, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(.5, .5) };
    private readonly Grid _reboundHost = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed, UseLayoutRounding = true };
    private readonly IslandBorder _reboundBody = new() { IsHitTestVisible = false, ClipToBounds = true, MaterialOpacity = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _reboundInner = new() { IsHitTestVisible = false };
    // A pixel theme's grain on the island (DressReboundVisuals) stays where the island's own lies as the island's ends move
    // (SetReboundWidth): laid from the island's left end, it slid with it, and the island's middle seemed to move.
    private readonly TranslateTransform _grainShift = new();
    private readonly Grid _reboundContentSlot = new() { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly CompactShadowView _reboundShadow = new() { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly Grid _reboundShadeGrid, _reboundGlowGrid, _reboundEdgeGrid;
    private readonly Image _shadeLeft, _shadeMid, _shadeRight, _glowLeft, _glowMid, _glowRight, _edgeLeft, _edgeMid, _edgeRight;

    private enum ReboundPhase { None, Enter, Glide, Exit }
    private ReboundPhase _reboundPhase;
    // Whether the shown item plays the rebound: the window is laid out for it, and the liquid's layers draw nothing.
    private bool _reboundUsed;
    // The island at rest on the monitor and on the stage, its middle on the stage, and the width it shows, pinches in to and
    // springs to (the notice's).
    private Rect _restMonitor, _restIsland;
    private double _cx, _currentWidth, _targetWidth;
    // Raised when the animations of the widths, of the backlight or of the fades stop: a completion of one stopped since does nothing.
    private int _widthGen, _glowGen;
    private double _sliceDpi = 1, _slicePad;
    private ReboundSlice? _sliceShade, _sliceGlow, _sliceEdge;
    private (IslandForm Form, double H, double Sh, double Tr, double Br, double Dpi, double StageH, double RestY, Color Light, Color EdgeColor)? _sliceGlowKey;

    private static readonly IEasingFunction CubicInOutEase = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });
    private static readonly IEasingFunction CubicOutEase = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction SineInOutEase = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });

    private sealed record ReboundSlice(BitmapSource Left, BitmapSource Mid, BitmapSource Right, double CapDip, double PadDip);

    // The rebound's animations draw at the pace of the liquid's frames (Motion.FrameRate): the display's, half of it above 180 Hz.
    private static T Paced<T>(T timeline) where T : Timeline { Timeline.SetDesiredFrameRate(timeline, Motion.FrameRate); return timeline; }

    // The width's spring (NoticeSpring), stepped by the island's own frames (Motion): a frame moves it on by the time since the
    // last one, a frame and a half's at most, so that a frame drawn late (in software, the frames that lay a window out or
    // uncover the island take several) holds it back for a moment rather than letting it jump ahead.
    private NoticeSpring _spring;
    private double _springT, _springEnd, _springLast = double.NaN;
    private Action? _springDone;
    private bool _springMoving;
    // The speed of a spring stopped by the next change (ClearReboundWidths), which the next spring carries on.
    private double _heldSpeed, _heldAt = double.NegativeInfinity;

    private void RunSpring(NoticeSpring spring, Action done)
    {
        _widthGen++;
        int gen = _widthGen;
        _spring = spring; _springT = 0; _springLast = double.NaN; _springDone = done; _springMoving = true;
        _springEnd = spring.Lands;
        SetReboundWidth(spring.From);
        Motion.Start(_reboundBody, now => StepSpring(now, gen));
    }

    private bool StepSpring(double now, int gen)
    {
        if (gen != _widthGen) return false;
        double frame = 1.0 / Math.Max(30, Motion.FrameRate);
        // Far later (the window was hidden and the frames stopped): at its end at once.
        if (!double.IsNaN(_springLast)) _springT += now - _springLast > 5 ? _springEnd : Math.Clamp(now - _springLast, 0, 1.5 * frame);
        _springLast = now;
        bool done = _springT >= _springEnd;
        SetReboundWidth(done ? _spring.To : _spring.At(_springT).Width);
        if (!done) return true;
        _springMoving = false;
        var finish = _springDone; _springDone = null;
        finish?.Invoke();
        return false;
    }

    // The speed the width moves at now: a spring under way's, or one just stopped by a change that is to carry it on.
    private double ReboundSpeed => _springMoving ? _spring.At(_springT).Speed : Eased.Now - _heldAt < .25 ? _heldSpeed : 0;

    // The island's width, and the backlight's round it, on whole device pixels and of the island's evenness, so that both ends
    // move together and the island stays centred on the same pixel: rounded each on its own by the layout, the ends stepped a
    // pixel to and fro, one and then the other, and the island trembled as it came to rest.
    private void SetReboundWidth(double width)
    {
        double px = _dpi > 0 ? _dpi : 1, at = Math.Max(1, width) * px;
        long even = (long)Math.Round(_restIsland.Width * px, MidpointRounding.AwayFromZero) % 2;
        double n = Math.Round(at);
        if ((long)n % 2 != even) n += at >= n ? 1 : -1;
        double w = Math.Max(1, n / px);
        _reboundBody.Width = w;
        _grainShift.X = _restIsland.Width > 0 ? (w - _restIsland.Width) / 2 : 0;
        _reboundShadeGrid.Width = Padded(w);
        _reboundGlowGrid.Width = Padded(w);
    }

    private void ClearReturnSnapshot()
    {
        StopFades(_returnImage);
        _returnImage.Source = null;
        _returnImage.Opacity = 0;
        _returnImage.Clip = null;
        _returnImage.Visibility = Visibility.Collapsed;
    }

    // Lets the backlight's pictures go, the images' own references too (else they stay in memory).
    private void ClearReboundSlices()
    {
        _sliceShade = null;
        _sliceGlow = null;
        _sliceEdge = null;
        _sliceGlowKey = null;
        Image[] images = [_shadeLeft, _shadeMid, _shadeRight, _glowLeft, _glowMid, _glowRight, _edgeLeft, _edgeMid, _edgeRight];
        foreach (var image in images) image.Source = null;
    }

    // The width of the pictures that stretch with the island and round it: the island's and the room their blur takes at each side.
    private double Padded(double width) => width + 2 * _slicePad;

    private void AttachContentHost(bool rebound)
    {
        Panel target = rebound ? _reboundContentSlot : _contentLayer;
        if (ReferenceEquals(VisualTreeHelper.GetParent(_content), target)) return;
        if (VisualTreeHelper.GetParent(_content) is Panel current) current.Children.Remove(_content);
        target.Children.Add(_content);
    }

    // The width the island shows while a notice with the rebound covers it, in the middle of its motion too; null otherwise. The
    // panel opening over the notice grows from it (MainWindow.SetExpanded).
    internal double? CoveringWidth => IsVisible && _reboundUsed && _part is null && _deck.IslandCovered && (_item is not null || _leaving) ? LiveReboundWidth() : null;

    // A picture of the island's own content over the island the notice takes over (Present): it fades out as the island springs
    // (StartReboundEnter), so that the island moves at once instead of standing while its content fades first.
    private void ShowIslandPicture(System.Windows.Media.Imaging.BitmapSource picture)
    {
        if (!(_restIsland.Width > 0 && _restIsland.Height > 0)) return;
        StopFades(_returnImage);
        _returnImage.Source = picture;
        _returnImage.Clip = null;
        _returnImage.Width = _restIsland.Width;
        _returnImage.Height = _restIsland.Height;
        _returnImage.RenderTransform = Mirrors(_frame) ? FlipY : Transform.Identity;
        _returnImage.Opacity = 1;
        _returnImage.Visibility = Visibility.Visible;
    }

    // The width the island shows now, in the middle of an animation too.
    private double LiveReboundWidth()
    {
        double w = _reboundBody.Width;
        return double.IsFinite(w) && w > 0 ? w : (_currentWidth > 0 ? _currentWidth : _restIsland.Width);
    }

    // Stops the rebound's motion: the widths and the backlight. The fades of the words and the buttons stay (ClearReboundFades):
    // a notice without the rebound fades its words in itself (Begin), and stopping its motion must not leave them unseen.
    private void ClearReboundMotion()
    {
        ClearReboundWidths();
        ClearReboundGlow();
        ClearReboundShake();
    }

    // Stops the pulse of a staying notice (PulseReboundIsland): the island back at its width.
    private void ClearReboundShake()
    {
        if (!_pulsing) return;
        _pulsing = false;
        _widthGen++;
        if (_reboundPhase == ReboundPhase.None && _targetWidth > 0) SetReboundWidth(_targetWidth);
    }

    // Stops the backlight's flash alone.
    private void ClearReboundGlow()
    {
        _glowGen++;
        StopFades(_reboundShadeGrid, _reboundGlowGrid, _reboundEdgeGrid);
    }

    // Stops the fades the rebound plays itself: the words and the buttons, and the island's own content coming back.
    private void ClearReboundFades()
    {
        StopFades(_content, _buttons, _returnImage);
    }

    private bool UsesRebound(NoticeEffect effect, bool hasPart)
        => MotionAllowed && effect is NoticeEffect.Rebound or NoticeEffect.ReboundGlow
           && Form is IslandForm.Notch or IslandForm.Capsule && !hasPart && !_frame.Across;

    private Rect ReboundRect(double width)
    {
        double w = Math.Max(1, width);
        return new Rect(_cx - w / 2, _restIsland.Y, w, _restIsland.Height);
    }

    // How far inside the notice's width its ends may come, both together: under a third of the room the content leaves at each
    // end (CollapsedShape.Inset), and clear of a capsule's round end, which narrows the island from a quarter of its height in.
    // Allowed the whole room, the island at its narrowest closed in on the words.
    private const double InwardShare = .3;
    private double InwardRoom() => 2 * Math.Min(InwardShare * _shape.Inset, Math.Max(0, _shape.Inset - _restIsland.Height / 4));

    private double ReboundSidePad()
        => Math.Max(36 * _k, (_look.ShadowBlur + _look.ShadowDepth + 12) * Math.Max(1, _k));

    // The notice's width: what its content asks for (BuildContentCore), narrower or wider than the island, at most three quarters
    // of the monitor and the room it leaves for the spring; on whole device pixels and of the same evenness as the island's, so
    // that both stay centred on the same pixel.
    private double MeasureTargetWidth(Rect restMonitor, double scale, DipRect monitor)
    {
        double dpi = scale > 0 ? scale : 1;
        double cxMon = restMonitor.X + restMonitor.Width / 2;
        double sidePad = ReboundSidePad() + 4;
        double maxSymmetric = 2 * Math.Min(cxMon - sidePad, monitor.Width - sidePad - cxMon);
        double minWidth = Math.Max(72 * _shape.Scale, _shape.BottomRadius * 2 + 18 * _shape.Scale);
        double maxWidth = Math.Min(maxSymmetric / NoticeRebound.MaxPeakRoomFactor, monitor.Width * NoticeRebound.MostOfScreen);
        double desired = BuildContentCore(maxWidth, measureOnly: true, out bool withIcon, out double buttons);
        if (withIcon) minWidth = Math.Max(minWidth, 2 * _shape.Inset + Math.Round(20 * _shape.Scale) + Math.Round(8 * _shape.Scale) + 48 * _shape.Scale);
        double clamped = NoticeRebound.TargetWidth(desired, minWidth, maxWidth, restMonitor.Width);
        // The buttons were measured with the widest room: at the width found, their labels have less (BuildButtons' labelRoom), and
        // a label cut short leaves a question's options out. The width grows until they take the room they were measured with.
        for (int i = 0; i < 4 && buttons > 0 && clamped < maxWidth; i++)
        {
            double shown = BuildButtons(_shape.Scale, _shape.Inset, Math.Max(0, clamped - 2 * _shape.Inset), measureOnly: true);
            if (shown >= buttons - .5) break;
            clamped = Math.Min(maxWidth, clamped + Math.Max(buttons - shown, 4 * _shape.Scale));
        }
        double restPx = Math.Round(restMonitor.Width * dpi, MidpointRounding.AwayFromZero);
        double targetPx = Math.Ceiling(clamped * dpi - 1e-6);
        if ((long)targetPx % 2 != (long)restPx % 2) targetPx += 1;
        if (targetPx / dpi > maxWidth && targetPx >= 2) targetPx -= 2;
        return Math.Max(1, targetPx / dpi);
    }

    private void DressReboundVisuals()
    {
        var corners = new CornerRadius(_shape.TopRadius, _shape.TopRadius, _shape.BottomRadius, _shape.BottomRadius);
        _reboundBody.Background = Fill;
        _reboundBody.Gradient = _look.Gradient;
        _reboundBody.RimBrush = Rim;
        _reboundBody.RimWidth = _look.RimWidth;
        // A pixel theme's island as the panel draws it (PanelLook.Dress): its steps, its bevel and its grain.
        var palette = PanelTheme.Current;
        bool pixel = !_look.HighContrast && palette.Effects.Pixel > 0;
        _reboundBody.Pixel = pixel ? palette.Effects.Pixel : 0;
        _reboundBody.BevelBrush = pixel ? PanelTheme.BevelBrush(palette) : null;
        if (pixel && PanelTheme.Texture(palette, _dpi > 0 ? _dpi : 1) is { } grain)
        {
            var shifted = grain.Clone();
            shifted.Transform = _grainShift;
            _reboundBody.Pattern = shifted;
        }
        else _reboundBody.Pattern = _look.Pattern;
        _reboundBody.SurfaceOpacity = _surfaceOpacity;
        _reboundBody.MaterialOpacity = 1;
        _reboundBody.CornerRadius = corners;
        _reboundBody.ShoulderRadius = _shape.Shoulder;
        _reboundBody.TopRimOpacity = Form == IslandForm.Notch && IslandBorder.IsTopDocked(_shape.Shoulder, corners) ? 0 : 1;

        // The shadow the island casts, where the island casts one (MainWindow.ApplySurface: none over a see-through surface).
        var cast = _deck.IslandShadow;
        _reboundShadow.CopyFrom(cast);
        _reboundShadow.SyncShape(corners, _shape.Shoulder);
        _reboundShadow.Visibility = cast.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    // The ends of a picture cut in three: wide enough for the island's rounded end and a little more; and the width of the middle
    // a picture is made with.
    private (double InnerCap, double MidRef) SliceCaps()
    {
        double innerCap = Form == IslandForm.Notch ? _shape.Shoulder + _shape.BottomRadius + 2 : Math.Max(_shape.TopRadius, _shape.BottomRadius) + 2;
        return (innerCap, Math.Max(16, innerCap * 1.125));
    }

    // The rebound's fades (the picture of the island's own content, the words and the buttons, the backlight as it leaves),
    // stepped by the island's own frames as the width's spring is (RunSpring): a frame moves them on by a frame and a half at
    // most. Played by WPF's clock, a fade lost the time of a frame drawn late, and the frame that hands the island over to this
    // window takes some 0.1 s in software: the island's content, meant to fade over 0.14 s, went from whole to faint in that
    // one frame, read as the island flashing.
    private sealed class Fader
    {
        public required UIElement Element;
        public double From, To, Start, Seconds;
        public required IEasingFunction Ease;
        public Action? Done;
    }
    private readonly List<Fader> _faders = [];
    private double _fadeClock, _fadeLast = double.NaN;
    private bool _fading;

    private void FadeOnFrames(UIElement element, double from, double to, double seconds, double delay, IEasingFunction ease, Action? done = null)
    {
        StopFades(element);
        element.Opacity = from;
        _faders.Add(new Fader { Element = element, From = from, To = to, Start = _fadeClock + delay, Seconds = Math.Max(.001, seconds), Ease = ease, Done = done });
        if (_fading) return;
        _fading = true; _fadeLast = double.NaN;
        Motion.Start(_stage, StepFades);
    }

    private bool StepFades(double now)
    {
        double frame = 1.0 / Math.Max(30, Motion.FrameRate);
        if (!double.IsNaN(_fadeLast)) _fadeClock += now - _fadeLast > 5 ? 1000 : Math.Clamp(now - _fadeLast, 0, 1.5 * frame);
        _fadeLast = now;
        foreach (var fader in _faders.ToList())
        {
            if (!_faders.Contains(fader)) continue;
            double p = Math.Clamp((_fadeClock - fader.Start) / fader.Seconds, 0, 1);
            fader.Element.Opacity = fader.From + (fader.To - fader.From) * fader.Ease.Ease(p);
            if (p < 1) continue;
            _faders.Remove(fader);
            fader.Done?.Invoke();
        }
        if (_faders.Count > 0) return true;
        _fading = false;
        return false;
    }

    // Stops the fades of these, each at the opacity it has reached; WPF's own animations of it too.
    private void StopFades(params UIElement[] elements)
    {
        foreach (var element in elements)
        {
            element.BeginAnimation(OpacityProperty, null);
            _faders.RemoveAll(f => f.Element == element);
        }
    }

    private static DoubleAnimationUsingKeyFrames MakeGlowOpacityAnim(double delaySec, double peakScale)
    {
        var anim = new DoubleAnimationUsingKeyFrames { BeginTime = delaySec > 0 ? TimeSpan.FromSeconds(delaySec) : TimeSpan.Zero };
        ReadOnlySpan<(double T, double V)> keys = [(0, 0), (.12, 1), (.30, .12), (.42, 1), (.75, 0)];
        foreach (var (t, v) in keys)
        {
            var kt = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t));
            anim.KeyFrames.Add(t == 0
                ? new DiscreteDoubleKeyFrame(0, kt)
                : new EasingDoubleKeyFrame(v * peakScale, kt, SineInOutEase));
        }
        return Paced(anim);
    }

    private void HideReboundGlow()
    {
        _reboundShadeGrid.BeginAnimation(OpacityProperty, null); _reboundShadeGrid.Opacity = 0; _reboundShadeGrid.Visibility = Visibility.Collapsed;
        _reboundGlowGrid.BeginAnimation(OpacityProperty, null); _reboundGlowGrid.Opacity = 0; _reboundGlowGrid.Visibility = Visibility.Collapsed;
        _reboundEdgeGrid.BeginAnimation(OpacityProperty, null); _reboundEdgeGrid.Opacity = 0; _reboundEdgeGrid.Visibility = Visibility.Collapsed;
    }

    // The island has reached the notice's width: it stays there, its outline clipped once for good (IslandBorder.SettledClip).
    private void SettleReboundWidth()
    {
        _reboundPhase = ReboundPhase.None;
        _currentWidth = _targetWidth;
        _island = ReboundRect(_targetWidth);
        SetReboundWidth(_targetWidth);
        _reboundBody.SettledClip = true;
    }

    private void StartReboundEnter()
    {
        double fromW = LiveReboundWidth(), speed = ReboundSpeed;
        // A notice that came while the last one sprang back: the island's own content, part faded in, fades out again as it pinches.
        double back = _returnImage.Visibility == Visibility.Visible && _returnImage.Source is not null ? _returnImage.Opacity : 0;
        ClearReboundMotion();
        ClearReboundFades();
        if (back > .001) FadeOnFrames(_returnImage, back, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase, ClearReturnSnapshot);
        else ClearReturnSnapshot();
        _reboundHost.Visibility = Visibility.Visible;
        AttachContentHost(true);
        DressReboundVisuals();
        _shadow.Shown = 0;
        _reboundPhase = ReboundPhase.Enter;
        _reboundBody.SettledClip = false;
        var spring = NoticeRebound.Enter(fromW, _targetWidth, speed, _shape.Scale, InwardRoom());
        // The words show whole from the start: from an island narrower than they need, once it has grown wide enough.
        double clear = _targetWidth - InwardRoom();
        double wordsAt = Math.Max(NoticeRebound.ContentFadeInStart, fromW < clear ? spring.Reaches(clear) : 0);

        // The buttons take the pointer once they show.
        _content.Opacity = 0;
        _buttons.Opacity = 0;
        _buttons.IsHitTestVisible = false;

        if (_effect == NoticeEffect.ReboundGlow) StartReboundGlow(NoticeRebound.GlowDelay);
        else HideReboundGlow();

        RunSpring(spring, SettleReboundWidth);
        FadeOnFrames(_content, 0, 1, NoticeRebound.ContentFadeInDuration, wordsAt, CubicOutEase);
        FadeOnFrames(_buttons, 0, 1, NoticeRebound.ContentFadeInDuration, wordsAt, CubicOutEase, () => _buttons.IsHitTestVisible = true);
    }

    // The backlight's flash round the island: its shade, glow and edge light brighten twice and fade (MakeGlowOpacityAnim), after
    // delay seconds. The widths are left to the caller: they move with the island on its way in, and stay as they are after.
    private void StartReboundGlow(double delay)
    {
        ClearReboundGlow();
        int glows = _glowGen;
        EnsureReboundGlowSlices();
        _reboundShadeGrid.Visibility = _sliceShade is not null ? Visibility.Visible : Visibility.Collapsed;
        _reboundGlowGrid.Visibility = _sliceGlow is not null ? Visibility.Visible : Visibility.Collapsed;
        _reboundEdgeGrid.Visibility = _sliceEdge is not null ? Visibility.Visible : Visibility.Collapsed;
        double shadePeak = ShadeMost * new ThemeColor(255, _light.R, _light.G, _light.B).Luminance;
        var glowOpacityAnim = MakeGlowOpacityAnim(delay, 1);
        glowOpacityAnim.Completed += (_, _) => { if (glows == _glowGen) HideReboundGlow(); };
        _reboundGlowGrid.BeginAnimation(OpacityProperty, glowOpacityAnim);
        _reboundShadeGrid.BeginAnimation(OpacityProperty, MakeGlowOpacityAnim(delay, shadePeak));
        _reboundEdgeGrid.BeginAnimation(OpacityProperty, MakeGlowOpacityAnim(delay, EdgeLight().Strength));
    }

    // A staying notice that came in with the rebound plays again (AttentionCoordinator.PersistentReplay): the island keeps its
    // width and shakes in its place, and with the backlight on, the backlight flashes halfway to the next shake, so that the two
    // take turns and never play together.
    private void ReplayRebound()
    {
        PulseReboundIsland();
        double lit = 0;
        if (_effect == NoticeEffect.ReboundGlow)
        {
            var light = Light();
            if (light != _light) { _light = light; Relight(); }
            if (_reboundPhase == ReboundPhase.None)
            {
                _reboundShadeGrid.Width = Padded(_targetWidth);
                _reboundGlowGrid.Width = Padded(_targetWidth);
            }
            double between = AttentionCoordinator.PersistentReplay.TotalSeconds / 2;
            StartReboundGlow(between);
            lit = between + IslandLiquid.GlowLength;
        }
        _replay.Interval = AttentionCoordinator.PersistentReplay; _replay.Start();
        if (_item is { IsNotice: true }) Center.Playing(_deck, TimeSpan.FromSeconds(Math.Max(NoticeRebound.PulseSeconds, lit) / Pace + Rest));
    }

    // The pulse: the island's ends spring out and back round its middle, which stays, with its words (NoticeRebound.PulseAt).
    // Stepped by the island's own frames as its springs are (RunSpring), on whole device pixels at both ends (SetReboundWidth).
    private bool _pulsing;
    private double _pulseT, _pulseLast = double.NaN;

    private void PulseReboundIsland()
    {
        if (_reboundPhase != ReboundPhase.None || !(_targetWidth > 0)) return;
        _widthGen++;
        int gen = _widthGen;
        _pulsing = true; _pulseT = 0; _pulseLast = double.NaN;
        _reboundBody.SettledClip = false;
        double reach = NoticeRebound.PulseDip * _shape.Scale, width = _targetWidth;
        Motion.Start(_reboundBody, now =>
        {
            if (gen != _widthGen) return false;
            double frame = 1.0 / Math.Max(30, Motion.FrameRate);
            if (!double.IsNaN(_pulseLast)) _pulseT += now - _pulseLast > 5 ? NoticeRebound.PulseSeconds : Math.Clamp(now - _pulseLast, 0, 1.5 * frame);
            _pulseLast = now;
            bool done = _pulseT >= NoticeRebound.PulseSeconds;
            SetReboundWidth(done ? width : width + 2 * reach * NoticeRebound.PulseAt(_pulseT));
            if (!done) return true;
            _pulsing = false;
            _reboundBody.SettledClip = true;
            return false;
        });
    }

    // The notice changed in place and asks for another width: the island glides there from the width it shows. On its way in,
    // only the widths change course; its words go on fading in and the backlight goes on playing.
    private void StartReboundGlide()
    {
        double fromW = LiveReboundWidth(), speed = ReboundSpeed;
        bool entering = _reboundPhase == ReboundPhase.Enter;
        ClearReboundWidths();
        _reboundPhase = ReboundPhase.Glide;
        _reboundBody.SettledClip = false;
        if (!entering)
        {
            ClearReboundFades();
            _content.Opacity = 1;
            _buttons.Opacity = 1;
            _buttons.IsHitTestVisible = true;
        }

        RunSpring(NoticeRebound.Glide(fromW, _targetWidth, speed, _shape.Scale, InwardRoom()), SettleReboundWidth);
    }

    // Stops the width's spring alone, where it is: the next change starts from the width it shows, carrying its speed on
    // (ReboundSpeed).
    private void ClearReboundWidths()
    {
        if (_springMoving) { _heldSpeed = _spring.At(_springT).Speed; _heldAt = Eased.Now; }
        _widthGen++;
        _springMoving = false;
    }

    // The shown notice changed in place (Update): its content is laid out again, and the island follows the width it now asks for.
    private void UpdateReboundLayout()
    {
        if (!UsesRebound(Played, PartOf(_item) is not null)) { Present(_item!); return; }
        var (_, _, scale) = WindowsHost.MonitorScreen(_deck.HotkeyMonitor) ?? WindowsHost.PrimaryScreen();
        var monitor = _deck.MonitorBoundsDip;
        double before = _targetWidth;
        double nextTarget = MeasureTargetWidth(_restMonitor, scale, monitor);
        double liveW = LiveReboundWidth();
        double exitPeak = NoticeRebound.Return(nextTarget, _restIsland.Width, 0, _shape.Scale).Range().Most;
        double glidePeak = NoticeRebound.Glide(liveW, nextTarget, ReboundSpeed, _shape.Scale).Range().Most;
        double neededHalf = Math.Max(Math.Max(glidePeak, exitPeak), Math.Max(nextTarget, liveW)) / 2 + ReboundSidePad();
        if (_cx - neededHalf < 0 || _cx + neededHalf > _stageRect.Width)
        {
            // The window is too narrow for the new width's spring: laid out again round the width shown.
            _currentWidth = liveW;
            Layout(preserveWidth: true);
            Dress();
            NoticeNative.BringToTop(new WindowInteropHelper(this).Handle);
        }
        else
        {
            _targetWidth = nextTarget;
            double tx = _cx - _targetWidth / 2;
            Canvas.SetLeft(_hit, tx); _hit.Width = _targetWidth;
            _buttons.Width = _targetWidth;
            _content.Width = _targetWidth;
            _reboundContentSlot.Width = _targetWidth;
        }
        BuildContent();
        // Not started yet: the entrance starts from the width found (StartMotion).
        if (_awaitingStart) return;
        bool changed = _reboundPhase == ReboundPhase.Enter ? Math.Abs(_targetWidth - before) > .5 : Math.Abs(_targetWidth - liveW) > 1;
        if (changed) StartReboundGlide();
        else if (_reboundPhase == ReboundPhase.None)
        {
            _content.Opacity = 1;
            _buttons.Opacity = 1;
            SettleReboundWidth();
        }
    }

    private void StartExitRebound(int generation)
    {
        _liquid = null;
        double liveW = LiveReboundWidth(), speed = ReboundSpeed;
        double glow0 = _reboundGlowGrid.Visibility == Visibility.Visible ? _reboundGlowGrid.Opacity : 0;
        double shade0 = _reboundShadeGrid.Visibility == Visibility.Visible ? _reboundShadeGrid.Opacity : 0;
        double edge0 = _reboundEdgeGrid.Visibility == Visibility.Visible ? _reboundEdgeGrid.Opacity : 0;
        double content0 = _content.Opacity;
        double buttons0 = _buttons.Opacity;
        ClearReboundMotion();
        ClearReboundFades();

        _buttons.IsHitTestVisible = false;
        // The island's own content shows again only once the island has landed on its width, on the island itself (Finish): a
        // picture of it laid over the island as it sprang back showed it cut by the island's ends and stretched with them, and
        // where the picture gave way to the island, the content moved to where it now was.
        ClearReturnSnapshot();
        _deck.HoldIslandContent();

        _reboundPhase = ReboundPhase.Exit;
        _reboundBody.SettledClip = false;
        _targetWidth = _restIsland.Width;
        var spring = NoticeRebound.Return(liveW, _targetWidth, speed, _shape.Scale);

        if (glow0 > 0.001 || shade0 > 0.001 || edge0 > 0.001)
        {
            FadeOnFrames(_reboundGlowGrid, glow0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
            FadeOnFrames(_reboundShadeGrid, shade0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
            FadeOnFrames(_reboundEdgeGrid, edge0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
        }

        RunSpring(spring, () =>
        {
            if (generation == _generation && _item is null) Finish(reveal: true, keepIsland: true);
            else StopMotion(resetRebound: true, keepReturn: true);
        });
        FadeOnFrames(_content, content0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
        FadeOnFrames(_buttons, buttons0, 0, Math.Min(0.09, NoticeRebound.ExitFadeSeconds), 0, CubicInOutEase);
    }

    // The next notice in this one's place does not spring (another level that plays the liquid, say): the island springs back to
    // its own width first, its words fading as it goes, and the next notice starts there (Begin). Started at once, the island
    // went from this notice's width to its own in a single frame.
    private void SpringBackForNext(int generation)
    {
        double liveW = LiveReboundWidth(), speed = ReboundSpeed;
        double glow0 = _reboundGlowGrid.Visibility == Visibility.Visible ? _reboundGlowGrid.Opacity : 0;
        double shade0 = _reboundShadeGrid.Visibility == Visibility.Visible ? _reboundShadeGrid.Opacity : 0;
        double edge0 = _reboundEdgeGrid.Visibility == Visibility.Visible ? _reboundEdgeGrid.Opacity : 0;
        double content0 = _content.Opacity, buttons0 = _buttons.Opacity;
        ClearReboundMotion();
        _buttons.IsHitTestVisible = false;
        _reboundPhase = ReboundPhase.Exit;
        _reboundBody.SettledClip = false;
        _targetWidth = _restIsland.Width;
        if (glow0 > 0.001 || shade0 > 0.001 || edge0 > 0.001)
        {
            FadeOnFrames(_reboundGlowGrid, glow0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
            FadeOnFrames(_reboundShadeGrid, shade0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
            FadeOnFrames(_reboundEdgeGrid, edge0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
        }
        FadeOnFrames(_content, content0, 0, NoticeRebound.ExitFadeSeconds, 0, CubicInOutEase);
        FadeOnFrames(_buttons, buttons0, 0, Math.Min(0.09, NoticeRebound.ExitFadeSeconds), 0, CubicInOutEase);
        RunSpring(NoticeRebound.Return(liveW, _targetWidth, speed, _shape.Scale), () =>
        {
            if (generation != _generation || _item is null) return;
            _currentWidth = _restIsland.Width;
            Begin(true, generation);
        });
    }

    private Pen? _reboundGlowWidePen, _reboundGlowCorePen;
    private Pen[]? _reboundEdgePens;
    private Brush? _reboundNotchMask;

    private Brush ReboundNotchMask()
        => _reboundNotchMask ??= Freeze(new LinearGradientBrush(Colors.Transparent, Colors.Black,
            new Point(0, _k), new Point(0, Math.Max(2 * _k, _shape.Shoulder * 7 / 16))) { MappingMode = BrushMappingMode.Absolute });

    private static LinearGradientBrush RelativeFade((double Offset, double Alpha)[] stops, Color color, double strength)
    {
        var brush = new LinearGradientBrush { MappingMode = BrushMappingMode.RelativeToBoundingBox, StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        foreach (var (offset, alpha) in stops) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * strength * 255), color.R, color.G, color.B), offset));
        brush.Freeze();
        return brush;
    }

    private Pen ReboundGlowPen(bool wide, bool notch)
    {
        ref Pen? slot = ref (wide ? ref _reboundGlowWidePen : ref _reboundGlowCorePen);
        if (slot is not null) return slot;
        (double, double)[] stops = notch ? [(0, .6), (.06, .72), (.28, 1), (.72, 1), (.94, .72), (1, .6)] : [(0, .6), (.12, .78), (.32, 1), (.68, 1), (.88, .78), (1, .6)];
        double width = (notch ? (wide ? 12 : 3.8) : (wide ? 10 : 3.4)) * _k;
        return slot = Freeze(new Pen(RelativeFade(stops, _light, 1), width) { LineJoin = PenLineJoin.Round });
    }

    private Pen[] ReboundEdgePens(bool notch)
    {
        if (_reboundEdgePens is not null) return _reboundEdgePens;
        var (color, _) = EdgeLight();
        (double, double)[] stops = notch ? [(0, .6), (.06, .72), (.28, 1), (.72, 1), (.94, .72), (1, .6)] : [(0, .6), (.12, .78), (.32, 1), (.68, 1), (.88, .78), (1, .6)];
        ReadOnlySpan<double> depths = [6.0, 4.5, 3.2, 2.1, 1.2, 0.6];
        var pens = new Pen[depths.Length];
        double outer = 0;
        for (int i = 0; i < depths.Length; i++)
        {
            double target = EdgeMost * Math.Exp(-Math.Pow(depths[i] / 2.2, 1.3));
            double alpha = 1 - (1 - target) / (1 - outer);
            outer = target;
            pens[i] = Freeze(new Pen(RelativeFade(stops, color, alpha), 2 * depths[i] * _k) { LineJoin = PenLineJoin.Round });
        }
        return _reboundEdgePens = pens;
    }

    private double SliceDpi => _sliceDpi > 0 ? _sliceDpi : (_dpi > 0 ? _dpi : 1);

    private static Grid MakeSliceGrid(out Image left, out Image mid, out Image right)
    {
        var grid = new Grid { IsHitTestVisible = false };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        mid = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        right = new Image { Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(left, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(mid, BitmapScalingMode.Linear);
        RenderOptions.SetBitmapScalingMode(right, BitmapScalingMode.NearestNeighbor);
        Grid.SetColumn(left, 0); Grid.SetColumn(mid, 1); Grid.SetColumn(right, 2);
        grid.Children.Add(left); grid.Children.Add(mid); grid.Children.Add(right);
        return grid;
    }

    private static void ApplySliceToGrid(Image left, Image mid, Image right, ReboundSlice? slice)
    {
        if (slice is null) return;
        if (!ReferenceEquals(left.Source, slice.Left))
        {
            left.Source = slice.Left;
            left.Width = slice.PadDip + slice.CapDip;
            mid.Source = slice.Mid;
            right.Source = slice.Right;
            right.Width = slice.CapDip + slice.PadDip;
        }
    }

    private void EnsureReboundGlowSlices()
    {
        if (Form == IslandForm.Line || _shape is null || _stageRect.Height <= 0 || _restIsland.Height <= 0) return;
        double dpi = SliceDpi;
        var edgeColor = EdgeLight().Color;
        var key = (Form, _restIsland.Height, _shape.Shoulder, _shape.TopRadius, _shape.BottomRadius, dpi, _stageRect.Height, _restIsland.Y, _light, edgeColor);
        if (_sliceGlowKey != key)
        {
            ClearReboundSlices();
            _sliceGlowKey = key;
        }
        var (innerCap, midRef) = SliceCaps();
        double pad = ReboundSidePad();
        double h = _restIsland.Height;
        var corners = new CornerRadius(_shape.TopRadius, _shape.TopRadius, _shape.BottomRadius, _shape.BottomRadius);
        bool docked = IslandBorder.IsTopDocked(_shape.Shoulder, corners);
        bool notch = Form == IslandForm.Notch;

        if (_sliceShade is null)
        {
            var shadeBlur = new BlurEffect { Radius = 5.5 * 3 * _k, RenderingBias = RenderingBias.Quality };
            _sliceShade = BakeSlice(pad, innerCap, midRef, _stageRect.Height, _restIsland.Y, shadeBlur, (dc, refW) =>
            {
                var outline = IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners);
                dc.DrawGeometry(Brushes.Black, ShadePen(), outline);
            });
        }
        if (_sliceGlow is null)
        {
            var glowBlur = new BlurEffect { Radius = 3.2 * 3 * _k, RenderingBias = RenderingBias.Quality };
            _sliceGlow = BakeCombinedGlowSlice(pad, innerCap, midRef, _stageRect.Height, _restIsland.Y, glowBlur,
                (dc, refW) =>
                {
                    var stroke = notch && docked ? IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners, openTop: true) : IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners);
                    if (notch) dc.PushOpacityMask(ReboundNotchMask());
                    dc.DrawGeometry(null, ReboundGlowPen(wide: true, notch), stroke);
                    if (notch) dc.Pop();
                },
                (dc, refW) =>
                {
                    var stroke = notch && docked ? IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners, openTop: true) : IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners);
                    if (notch) dc.PushOpacityMask(ReboundNotchMask());
                    dc.DrawGeometry(null, ReboundGlowPen(wide: false, notch), stroke);
                    if (notch) dc.Pop();
                });
        }
        if (_sliceEdge is null)
        {
            double inset = EdgeInset * _k;
            var pens = ReboundEdgePens(notch);
            _sliceEdge = BakeSlice(0, innerCap, midRef, h, 0, null, (dc, refW) =>
            {
                var insetOutline = IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners, insetBy: inset);
                var stroke = notch && docked ? IslandBorder.BuildOutline(refW, h, _shape.Shoulder, corners, insetBy: inset, openTop: true) : insetOutline;
                dc.PushClip(insetOutline);
                if (notch) dc.PushOpacityMask(ReboundNotchMask());
                foreach (var pen in pens) dc.DrawGeometry(null, pen, stroke);
                if (notch) dc.Pop();
                dc.Pop();
            });
        }
        _slicePad = _sliceGlow?.PadDip ?? 0;
        ApplySliceToGrid(_shadeLeft, _shadeMid, _shadeRight, _sliceShade);
        ApplySliceToGrid(_glowLeft, _glowMid, _glowRight, _sliceGlow);
        ApplySliceToGrid(_edgeLeft, _edgeMid, _edgeRight, _sliceEdge);
    }

    private ReboundSlice BakeSlice(double padDip, double innerCapDip, double midRefDip, double totalHeightDip, double drawY, Effect? effect, Action<DrawingContext, double> draw)
    {
        double dpi = SliceDpi;
        int padPx = padDip > 0 ? (int)Math.Ceiling(padDip * dpi) : 0;
        int capPx = Math.Max(2, (int)Math.Ceiling(innerCapDip * dpi));
        int midRefPx = Math.Max(8, (int)Math.Ceiling(midRefDip * dpi));
        if (midRefPx % 2 != 0) midRefPx++;
        double pad = padPx / dpi, cap = capPx / dpi, midRef = midRefPx / dpi;
        double refW = 2 * cap + midRef, totalW = refW + 2 * pad;
        int totalPxW = 2 * padPx + 2 * capPx + midRefPx;
        int totalPxH = Math.Max(1, (int)Math.Ceiling(totalHeightDip * dpi));
        double totalH = totalPxH / dpi;
        var host = new Canvas { Width = totalW, Height = totalH, Background = Brushes.Transparent };
        host.Children.Add(new SliceElement(totalW, totalH, pad, drawY, refW, draw) { Width = totalW, Height = totalH, Effect = effect });
        return FinishBakeSlice(host, dpi, totalW, totalH, totalPxW, totalPxH, padPx, capPx, midRefPx, pad, cap);
    }

    private ReboundSlice BakeCombinedGlowSlice(double padDip, double innerCapDip, double midRefDip, double totalHeightDip, double drawY, Effect wideEffect, Action<DrawingContext, double> drawWide, Action<DrawingContext, double> drawCore)
    {
        double dpi = SliceDpi;
        int padPx = padDip > 0 ? (int)Math.Ceiling(padDip * dpi) : 0;
        int capPx = Math.Max(2, (int)Math.Ceiling(innerCapDip * dpi));
        int midRefPx = Math.Max(8, (int)Math.Ceiling(midRefDip * dpi));
        if (midRefPx % 2 != 0) midRefPx++;
        double pad = padPx / dpi, cap = capPx / dpi, midRef = midRefPx / dpi;
        double refW = 2 * cap + midRef, totalW = refW + 2 * pad;
        int totalPxW = 2 * padPx + 2 * capPx + midRefPx;
        int totalPxH = Math.Max(1, (int)Math.Ceiling(totalHeightDip * dpi));
        double totalH = totalPxH / dpi;
        var host = new Canvas { Width = totalW, Height = totalH, Background = Brushes.Transparent };
        host.Children.Add(new SliceElement(totalW, totalH, pad, drawY, refW, drawWide) { Width = totalW, Height = totalH, Effect = wideEffect });
        host.Children.Add(new SliceElement(totalW, totalH, pad, drawY, refW, drawCore) { Width = totalW, Height = totalH });
        return FinishBakeSlice(host, dpi, totalW, totalH, totalPxW, totalPxH, padPx, capPx, midRefPx, pad, cap);
    }

    private static ReboundSlice FinishBakeSlice(Canvas host, double dpi, double totalW, double totalH, int totalPxW, int totalPxH, int padPx, int capPx, int midRefPx, double pad, double cap)
    {
        host.Measure(new Size(totalW, totalH));
        host.Arrange(new Rect(0, 0, totalW, totalH));
        host.UpdateLayout();
        var bmp = new RenderTargetBitmap(totalPxW, totalPxH, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        bmp.Render(host);
        bmp.Freeze();

        int leftW = padPx + capPx;
        int midW = Math.Max(2, midRefPx / 2);
        int midX = leftW + (midRefPx - midW) / 2;
        int rightX = leftW + midRefPx;
        int rightW = leftW;
        static CroppedBitmap Crop(BitmapSource src, Int32Rect rect) { var c = new CroppedBitmap(src, rect); c.Freeze(); return c; }
        return new ReboundSlice(
            Crop(bmp, new Int32Rect(0, 0, leftW, totalPxH)),
            Crop(bmp, new Int32Rect(midX, 0, midW, totalPxH)),
            Crop(bmp, new Int32Rect(rightX, 0, rightW, totalPxH)),
            cap, pad);
    }

    private sealed class SliceElement(double totalW, double totalH, double padX, double drawY, double refW, Action<DrawingContext, double> draw) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, totalW, totalH));
            dc.PushTransform(new TranslateTransform(padX, drawY));
            draw(dc, refW);
            dc.Pop();
        }
    }
}
