namespace BrimDeck.Core.SettingsCenter;

public sealed record SettingPresetDiff(string SettingId, string Label, string FromValue, string ToValue);

public sealed record SettingsPreset(
    string Id,
    string NameZh,
    string NameEn,
    string SummaryZh,
    string SummaryEn,
    Action<DeckSettings> Apply)
{
    public string Name => Loc.T(NameZh, NameEn);
    public string Summary => Loc.T(SummaryZh, SummaryEn);
}

// Scoped undo record for a preset application: stores only touched scalar keys for the exact profile so it never
// clobbers unrelated edits, profile switches, or DPAPI secrets.
public sealed record PresetUndoPatch(Guid ProfileId, Action<DeckSettings> Restore);

// Four transparent, strictly non-destructive presets: modify only safe scalar behavior/performance/style preferences,
// NEVER touching user apps, credentials, cities, mailboxes, profiles, or custom themes.
public static class SettingsPresets
{
    public static IReadOnlyList<SettingsPreset> All { get; } =
    [
        new("saver",
            "省资源极简", "Minimal & Light",
            "省资源内存策略、关闭界面动效、精简为指示条收起样式",
            "Saver memory mode, animations off, minimal indicator collapsed style",
            s =>
            {
                s.MemoryMode = MemoryMode.Saver;
                s.Animations = false;
                s.Style = CompactStyle.Line;
            }),
        new("balanced",
            "日常均衡（默认）", "Balanced (Default)",
            "平衡内存策略、标准刘海收起、柔和动效与 0 延迟悬停展开",
            "Balanced memory mode, standard notch, smooth animations, instant hover",
            s =>
            {
                s.MemoryMode = MemoryMode.Balanced;
                s.Animations = true;
                s.AnimationDuration = SettingsCatalog.Defaults.AnimationDuration;
                s.Style = CompactStyle.Notch;
                s.ClickToExpand = false;
                s.OpenDelay = 0;
            }),
        new("visual",
            "高质视觉体验", "Rich Visuals",
            "流畅内存策略、开启柔和动效、天气点阵天空样式与收起音乐律动",
            "Smooth memory mode, animations on, dot-matrix weather sky, compact equalizer",
            s =>
            {
                s.MemoryMode = MemoryMode.Smooth;
                s.Animations = true;
                s.AnimationDuration = 360;
                s.Style = CompactStyle.Capsule;
                s.Weather.Style = WeatherViewStyle.DotMatrix;
                s.CapsuleEqualizer = true;
            }),
        new("focus",
            "游戏与专注勿扰", "Focus & Gaming",
            "全屏与最大化窗口自动隐匿、遵循系统专注时段、关闭悬停误触发",
            "Hide in fullscreen/maximized windows, respect Focus Assist, click to expand",
            s =>
            {
                s.Maximized = WindowBehavior.Line;
                s.Borderless = WindowBehavior.Hide;
                s.Exclusive = WindowBehavior.Hide;
                s.NoticeRespectFocus = true;
                s.ClickToExpand = true;
            }),
    ];

    public static IReadOnlyList<SettingPresetDiff> PreviewDiff(DeckSettings current, SettingsPreset preset)
    {
        var after = current.Copy();
        preset.Apply(after);
        after.Normalize();
        var diffs = new List<SettingPresetDiff>();
        void Check<T>(string id, string labelZh, string labelEn, T a, T b, Func<T, string> fmt)
        {
            if (!EqualityComparer<T>.Default.Equals(a, b))
                diffs.Add(new SettingPresetDiff(id, Loc.T(labelZh, labelEn), fmt(a), fmt(b)));
        }
        Check("general.startup.memoryMode", "资源占用", "Resource use", current.MemoryMode, after.MemoryMode,
            v => v switch { MemoryMode.Saver => Loc.T("省资源", "Saver"), MemoryMode.Smooth => Loc.T("流畅", "Smooth"), _ => Loc.T("平衡", "Balanced") });
        Check("general.interaction.animations", "界面动画", "Animations", current.Animations, after.Animations, OnOff);
        Check("general.interaction.animationDuration", "动画时长", "Animation duration", current.AnimationDuration, after.AnimationDuration, v => $"{v} ms");
        Check("appearance.collapsed.style", "收起样式", "Collapsed style", current.Style, after.Style,
            v => v switch { CompactStyle.Notch => Loc.T("刘海", "Notch"), CompactStyle.Capsule => Loc.T("胶囊", "Capsule"), _ => Loc.T("指示条", "Indicator") });
        Check("general.interaction.clickToExpand", "点击展开", "Click to expand", current.ClickToExpand, after.ClickToExpand, OnOff);
        Check("general.interaction.openDelay", "展开延迟", "Open delay", current.OpenDelay, after.OpenDelay, v => $"{v} ms");
        Check("general.window.maximized", "最大化窗口行为", "Maximized window", current.Maximized, after.Maximized, BehaviorText);
        Check("general.window.borderless", "无边框全屏行为", "Borderless fullscreen", current.Borderless, after.Borderless, BehaviorText);
        Check("general.window.exclusive", "独占全屏行为", "Exclusive fullscreen", current.Exclusive, after.Exclusive, BehaviorText);
        Check("notices.quiet.respectFocus", "遵循专注时段", "Respect Focus Assist", current.NoticeRespectFocus, after.NoticeRespectFocus, OnOff);
        Check("weather.display.style", "天气视图样式", "Weather view style", current.Weather.Style, after.Weather.Style,
            v => v == WeatherViewStyle.DotMatrix ? Loc.T("点阵天空", "Dot-matrix sky") : Loc.T("经典", "Standard"));
        Check("appearance.collapsed.parts", "胶囊音乐律动", "Capsule equalizer", current.CapsuleEqualizer, after.CapsuleEqualizer, OnOff);
        return diffs;
    }

    public static PresetUndoPatch CaptureUndo(DeckSettings before)
    {
        var memory = before.MemoryMode;
        var anim = before.Animations;
        var animDur = before.AnimationDuration;
        var style = before.Style;
        var click = before.ClickToExpand;
        var openDelay = before.OpenDelay;
        var max = before.Maximized;
        var borderless = before.Borderless;
        var exclusive = before.Exclusive;
        var focus = before.NoticeRespectFocus;
        var weatherStyle = before.Weather.Style;
        var capEq = before.CapsuleEqualizer;
        return new PresetUndoPatch(before.CurrentProfile, s =>
        {
            s.MemoryMode = memory;
            s.Animations = anim;
            s.AnimationDuration = animDur;
            s.Style = style;
            s.ClickToExpand = click;
            s.OpenDelay = openDelay;
            s.Maximized = max;
            s.Borderless = borderless;
            s.Exclusive = exclusive;
            s.NoticeRespectFocus = focus;
            s.Weather.Style = weatherStyle;
            s.CapsuleEqualizer = capEq;
        });
    }

    private static string OnOff(bool v) => v ? Loc.T("开", "On") : Loc.T("关", "Off");
    private static string BehaviorText(WindowBehavior b) => b switch
    {
        WindowBehavior.Normal => Loc.T("保持原有样式", "Keep style"),
        WindowBehavior.Line => Loc.T("显示为指示条", "As indicator"),
        WindowBehavior.PassThrough => Loc.T("开启鼠标穿透", "Pass-through"),
        _ => Loc.T("隐藏", "Hide")
    };
}
