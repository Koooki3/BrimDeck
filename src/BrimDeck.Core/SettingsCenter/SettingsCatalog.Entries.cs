using BrimDeck.Core.Activity;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

namespace BrimDeck.Core.SettingsCenter;

public static partial class SettingsCatalog
{
    private static IReadOnlyList<SettingDescriptor> BuildAllEntries()
    {
        var list = new List<SettingDescriptor>(240);

        // =========================================================================
        // 1. GENERAL (PageGeneral = 0)
        // =========================================================================
        list.AddRange([
            Prop("general.startup.launch", PageGeneral, "开机自启动", "Start with Windows",
                nameof(DeckSettings.StartupMode), s => s.StartupMode, (s, v) => s.StartupMode = v,
                kind: SettingControlKind.Choice,
                descZh: "选择关闭、普通或高优先级（系统服务）在登录 Windows 时启动 BrimDeck", descEn: "Choose Off, On, or High priority (startup service) when signing in to Windows",
                kwZh: ["开机", "自启", "启动", "登录启动", "高优先级", "启动服务", "autorun"], kwEn: ["boot", "startup", "autostart", "login", "high priority", "service"],
                applyEffect: ApplyEffect.StartupRegistration),

            Prop("general.startup.fullSpeed", PageGeneral, "提高运行优先级", "Higher run priority",
                nameof(DeckSettings.FullSpeed), s => s.FullSpeed, (s, v) => s.FullSpeed = v,
                level: SettingLevel.Advanced,
                descZh: "关闭 Windows 能效模式限制并提高进程调度优先级，减少后台响应延迟", descEn: "Disable Windows EcoQoS throttling and raise process scheduling priority",
                kwZh: ["运行优先级", "能效模式", "全速", "性能", "后台流畅"], kwEn: ["priority", "full speed", "ecoqos", "performance", "throttling"]),

            Prop("general.startup.trayIcon", PageGeneral, "显示托盘图标", "Show tray icon",
                nameof(DeckSettings.ShowTrayIcon), s => s.ShowTrayIcon, (s, v) => s.ShowTrayIcon = v,
                descZh: "在系统托盘保留图标以便快速打开设置与切换配置", descEn: "Keep an icon in the system tray for quick access",
                kwZh: ["托盘", "任务栏图标", "隐藏图标"], kwEn: ["tray", "notification area", "taskbar"]),

            Prop("general.startup.memoryMode", PageGeneral, "资源占用", "Resource use",
                nameof(DeckSettings.MemoryMode), s => s.MemoryMode, (s, v) => s.MemoryMode = v,
                kind: SettingControlKind.Choice,
                descZh: "在省资源、平衡、流畅三档内存回收策略之间切换", descEn: "Choose between Saver, Balanced, and Smooth memory policies",
                kwZh: ["内存", "省资源", "流畅", "性能", "占用", "省电", "卡顿", "回收"], kwEn: ["memory", "ram", "performance", "saver", "smooth", "balanced"]),

            Prop("general.appearance.settingsTheme", PageGeneral, "设置窗口主题", "Settings window theme",
                nameof(DeckSettings.Theme), s => s.Theme, (s, v) => s.Theme = v,
                kind: SettingControlKind.Choice,
                descZh: "跟随系统、浅色或深色外观", descEn: "Follow Windows theme, Light, or Dark",
                kwZh: ["深色", "浅色", "暗黑", "夜间模式", "护眼", "主题"], kwEn: ["dark", "light", "system", "appearance"]),

            Prop("general.appearance.language", PageGeneral, "界面语言", "Language",
                nameof(DeckSettings.Language), s => s.Language, (s, v) => s.Language = v,
                kind: SettingControlKind.Choice,
                descZh: "切换简体中文或英文界面", descEn: "Switch between Simplified Chinese and English",
                kwZh: ["中文", "英文", "语言", "翻译", "多语言"], kwEn: ["chinese", "english", "locale", "i18n"],
                applyEffect: ApplyEffect.RebuildWindow,
                isModified: s => !string.Equals(Loc.Normalize(s.Language), DefaultSettings.Language, StringComparison.OrdinalIgnoreCase),
                reset: (s, def) => s.Language = def.Language),

            Prop("general.appearance.timeZone", PageGeneral, "时区", "Time zone",
                nameof(DeckSettings.TimeZone), s => s.TimeZone, (s, v) => s.TimeZone = v,
                kind: SettingControlKind.Choice,
                descZh: "选择跟随系统或为时钟、日程、用量统计和节日指定时区", descEn: "Follow the system or choose a time zone for the clock, planner, usage and holidays",
                kwZh: ["时区", "时间", "UTC", "GMT", "时钟时区", "跨时区"], kwEn: ["time zone", "timezone", "utc", "gmt", "clock"]),

            Prop("general.appearance.scale", PageGeneral, "面板缩放", "Panel scale",
                nameof(DeckSettings.PanelScale), s => s.PanelScale, (s, v) => s.PanelScale = v,
                kind: SettingControlKind.Choice,
                descZh: "按 100% 或 150% 缩放收起与展开面板", descEn: "Scale the collapsed and expanded panel (100% or 150%)",
                kwZh: ["缩放", "放大", "高分屏", "DPI", "大小", "2K", "4K", "发糊", "模糊"], kwEn: ["dpi", "zoom", "hidpi", "size", "blurry"]),

            GroupEntry("general.appearance.transparency", PageGeneral, "背景透明度", "Background transparency",
                [
                    nameof(DeckSettings.CompactSurfaceTransparency), nameof(DeckSettings.ExpandedSurfaceTransparency),
                    nameof(DeckSettings.CompactRimTransparency), nameof(DeckSettings.ExpandedRimTransparency)
                ], kind: SettingControlKind.Slider,
                descZh: "分别调节收起与展开时的面板底色和边框透明度（0–100%）",
                descEn: "Adjust collapsed and expanded panel background and outline transparency (0–100%)",
                kwZh: ["透明度", "半透明", "背景透明", "通透", "边框透明"], kwEn: ["transparency", "opacity", "translucent", "rim", "outline"],
                isModified: s => s.CompactSurfaceTransparency != DefaultSettings.CompactSurfaceTransparency
                    || s.ExpandedSurfaceTransparency != DefaultSettings.ExpandedSurfaceTransparency
                    || s.CompactRimTransparency != DefaultSettings.CompactRimTransparency
                    || s.ExpandedRimTransparency != DefaultSettings.ExpandedRimTransparency,
                reset: (s, def) =>
                {
                    s.CompactSurfaceTransparency = def.CompactSurfaceTransparency;
                    s.ExpandedSurfaceTransparency = def.ExpandedSurfaceTransparency;
                    s.CompactRimTransparency = def.CompactRimTransparency;
                    s.ExpandedRimTransparency = def.ExpandedRimTransparency;
                }),

            GroupEntry("general.appearance.contentTransparency", PageGeneral, "文字与图标透明度", "Text and icon transparency",
                [nameof(DeckSettings.CompactContentTransparency), nameof(DeckSettings.ExpandedContentTransparency)],
                kind: SettingControlKind.Slider, level: SettingLevel.Advanced,
                descZh: "分别调节收起与展开时的文字、图标和图片透明度",
                descEn: "Adjust collapsed and expanded text, icon, and image transparency",
                kwZh: ["文字透明", "图标透明", "内容透明", "淡化"], kwEn: ["content transparency", "text opacity", "icon opacity"],
                isModified: s => s.CompactContentTransparency != DefaultSettings.CompactContentTransparency
                    || s.ExpandedContentTransparency != DefaultSettings.ExpandedContentTransparency,
                reset: (s, def) =>
                {
                    s.CompactContentTransparency = def.CompactContentTransparency;
                    s.ExpandedContentTransparency = def.ExpandedContentTransparency;
                }),

            Prop("general.appearance.font", PageGeneral, "界面字体", "Interface font",
                nameof(DeckSettings.UiFont), s => s.UiFont, (s, v) => s.UiFont = v,
                kind: SettingControlKind.Choice,
                descZh: "自定义面板显示的界面字体", descEn: "Choose a custom UI font for the panel",
                kwZh: ["字体", "发糊", "清晰度", "微软雅黑", "字形"], kwEn: ["font", "typeface", "blurry", "clarity"],
                applyEffect: ApplyEffect.RebuildWindow),

            Prop("general.appearance.settingsFollowsFont", PageGeneral, "设置窗口同步字体", "Use interface font in settings",
                nameof(DeckSettings.SettingsFollowsFont), s => s.SettingsFollowsFont, (s, v) => s.SettingsFollowsFont = v,
                level: SettingLevel.Advanced,
                descZh: "让设置窗口同样使用所选的界面字体", descEn: "Apply the chosen interface font to the settings window as well",
                kwZh: ["设置字体", "跟随字体"], kwEn: ["settings font", "follow font"],
                applyEffect: ApplyEffect.RebuildWindow),

            Prop("general.interaction.clickToExpand", PageGeneral, "点击展开面板", "Click to expand",
                nameof(DeckSettings.ClickToExpand), s => s.ClickToExpand, (s, v) => s.ClickToExpand = v,
                descZh: "开启后仅点击收起栏才展开，避免鼠标经过误触发", descEn: "Require clicking instead of hovering to expand the panel",
                kwZh: ["悬停", "误触", "点击展开", "防误触"], kwEn: ["hover", "click", "accidental", "trigger"]),

            Prop("general.interaction.openDelay", PageGeneral, "悬停展开延迟", "Open delay",
                nameof(DeckSettings.OpenDelay), s => s.OpenDelay, (s, v) => s.OpenDelay = v,
                kind: SettingControlKind.Number, level: SettingLevel.Advanced,
                descZh: "指针停留在收起栏多久后展开面板（毫秒）", descEn: "Milliseconds to hover before opening the panel",
                kwZh: ["展开延迟", "悬停时间", "灵敏度"], kwEn: ["hover delay", "open ms"],
                isReachable: s => !s.ClickToExpand, fallbackAnchorId: "general.interaction.clickToExpand"),

            Prop("general.interaction.closeDelay", PageGeneral, "离开收起延迟", "Close delay",
                nameof(DeckSettings.CloseDelay), s => s.CloseDelay, (s, v) => s.CloseDelay = v,
                kind: SettingControlKind.Number, level: SettingLevel.Advanced,
                descZh: "指针离开面板多久后自动收起（毫秒）", descEn: "Milliseconds after leaving before collapsing the panel",
                kwZh: ["收起延迟", "停留时间"], kwEn: ["collapse delay", "close ms"]),

            Prop("general.interaction.animations", PageGeneral, "界面动画", "Animations",
                nameof(DeckSettings.Animations), s => s.Animations, (s, v) => s.Animations = v,
                descZh: "开启或关闭面板展开、切换与动效动画", descEn: "Enable or disable panel transitions and animations",
                kwZh: ["动效", "动画", "流畅", "减弱动态效果", "省电"], kwEn: ["motion", "reduced motion", "transitions"]),

            Prop("general.interaction.animationDuration", PageGeneral, "动画时长", "Animation duration",
                nameof(DeckSettings.AnimationDuration), s => s.AnimationDuration, (s, v) => s.AnimationDuration = v,
                kind: SettingControlKind.Slider, level: SettingLevel.Advanced,
                descZh: "调整展开收起与过渡动画速度（100–1000 ms）", descEn: "Adjust transition duration (100–1000 ms)",
                kwZh: ["动画速度", "过渡时长"], kwEn: ["speed", "duration", "pace"],
                isReachable: s => s.Animations, fallbackAnchorId: "general.interaction.animations"),

            Prop("general.window.alwaysOnTop", PageGeneral, "始终置顶", "Always on top",
                nameof(DeckSettings.AlwaysOnTop), s => s.AlwaysOnTop, (s, v) => s.AlwaysOnTop = v,
                descZh: "保持灵动岛浮于普通应用窗口之上", descEn: "Keep BrimDeck above regular application windows",
                kwZh: ["置顶", "悬浮", "顶层"], kwEn: ["topmost", "pin", "floating"]),

            Prop("general.window.forceTopmost", PageGeneral, "强力置顶", "Force topmost",
                nameof(DeckSettings.ForceTopmost), s => s.ForceTopmost, (s, v) => s.ForceTopmost = v,
                level: SettingLevel.Expert,
                descZh: "定期夺回置顶层级以覆盖其他置顶窗口", descEn: "Reclaim topmost z-order over other topmost windows",
                kwZh: ["强置顶", "被遮挡", "任务栏遮挡"], kwEn: ["z-order", "topmost fight"],
                isReachable: s => s.AlwaysOnTop, fallbackAnchorId: "general.window.alwaysOnTop"),

            Prop("general.window.maximized", PageGeneral, "最大化窗口行为", "Maximized window behavior",
                nameof(DeckSettings.Maximized), s => s.Maximized, (s, v) => s.Maximized = v,
                kind: SettingControlKind.Choice,
                descZh: "前台窗口最大化时面板的表现（保持/指示条/隐藏/穿透）", descEn: "Panel behavior when the foreground window is maximized",
                kwZh: ["最大化", "遮挡标题栏", "躲避", "自动隐藏"], kwEn: ["maximize", "dodge", "auto hide"]),

            Prop("general.window.borderless", PageGeneral, "无边框全屏行为", "Borderless fullscreen behavior",
                nameof(DeckSettings.Borderless), s => s.Borderless, (s, v) => s.Borderless = v,
                kind: SettingControlKind.Choice,
                descZh: "无边框全屏游戏或视频时面板的表现", descEn: "Panel behavior during borderless fullscreen apps or games",
                kwZh: ["无边框全屏", "游戏防遮挡", "看视频", "全屏隐藏"], kwEn: ["borderless", "gaming", "video", "fullscreen"]),

            Prop("general.window.exclusive", PageGeneral, "独占全屏行为", "Exclusive fullscreen behavior",
                nameof(DeckSettings.Exclusive), s => s.Exclusive, (s, v) => s.Exclusive = v,
                kind: SettingControlKind.Choice,
                descZh: "独占全屏游戏或演示时面板的表现", descEn: "Panel behavior during exclusive fullscreen apps",
                kwZh: ["独占全屏", "游戏", "打游戏", "全屏防遮挡"], kwEn: ["exclusive", "gaming", "directx"]),

            Prop("general.window.occupied", PageGeneral, "顶部区域被占时行为", "Occupied edge behavior",
                nameof(DeckSettings.Occupied), s => s.Occupied, (s, v) => s.Occupied = v,
                kind: SettingControlKind.Choice, level: SettingLevel.Advanced,
                descZh: "窗口停靠覆盖顶部边缘时面板的表现", descEn: "Panel behavior when a window occupies the top edge",
                kwZh: ["顶边占用", "贴边", "躲避"], kwEn: ["occupied", "overlap", "edge"]),

            Prop("general.window.backgroundWindows", PageGeneral, "检测背景全屏窗口", "Check background fullscreen windows",
                nameof(DeckSettings.BackgroundWindows), s => s.BackgroundWindows, (s, v) => s.BackgroundWindows = v,
                level: SettingLevel.Advanced,
                descZh: "小浮窗置于全屏应用之上时仍按底层全屏规则处理", descEn: "Respect fullscreen windows behind small foreground popups",
                kwZh: ["后台全屏", "底层窗口"], kwEn: ["background fullscreen"]),

            GroupEntry("general.window.fullscreenRules", PageGeneral, "按应用全屏例外规则", "Per-app fullscreen rules",
                [nameof(DeckSettings.FullscreenRules)], kind: SettingControlKind.List, level: SettingLevel.Advanced,
                disclosureGroup: "fullscreen-exceptions",
                descZh: "为特定游戏、浏览器或播放器单独指定最大化与全屏行为", descEn: "Override maximized and fullscreen behavior for specific apps",
                kwZh: ["全屏例外", "应用规则", "游戏白名单", "浏览器"], kwEn: ["exceptions", "per-app", "rules", "whitelist"],
                resetPolicy: ResetPolicy.UserDataNeverReset,
                isModified: s => s.FullscreenRules.Count > 0),

            Prop("general.window.pixelShift", PageGeneral, "像素位移（防 OLED 烧屏）", "Pixel shift (OLED burn-in protection)",
                nameof(DeckSettings.PixelShift), s => s.PixelShift, (s, v) => s.PixelShift = v,
                level: SettingLevel.Advanced,
                descZh: "收起的面板每 2 分钟移动 1 个像素，降低 OLED 烧屏风险", descEn: "Move the collapsed panel by 1 pixel every 2 minutes to lower the risk of OLED burn-in",
                kwZh: ["像素位移", "烧屏", "OLED", "防烧屏", "护屏"], kwEn: ["pixel shift", "oled", "burn-in", "screen protection"]),

            Prop("general.compat.clickThrough", PageGeneral, "鼠标穿透", "Mouse pass-through",
                nameof(DeckSettings.ClickThrough), s => s.ClickThrough, (s, v) => s.ClickThrough = v,
                descZh: "让点击直接穿透灵动岛落到底层窗口，仅通过快捷键唤醒", descEn: "Let clicks pass through the panel to windows beneath",
                kwZh: ["穿透", "点不到", "防挡鼠标", "游戏模式"], kwEn: ["click-through", "pass-through", "transparent clicks"]),

            Prop("general.compat.clickThroughPanel", PageGeneral, "穿透模式下允许操作展开面板", "Allow clicks on expanded panel in pass-through",
                nameof(DeckSettings.ClickThroughPanel), s => s.ClickThroughPanel, (s, v) => s.ClickThroughPanel = v,
                level: SettingLevel.Advanced,
                descZh: "通过快捷键展开面板后允许点击其内部控件", descEn: "Accept mouse clicks once expanded via shortcut during pass-through",
                kwZh: ["穿透展开", "可点击"], kwEn: ["pass-through panel"],
                isReachable: s => s.ClickThrough, fallbackAnchorId: "general.compat.clickThrough"),

            Prop("general.compat.clickThroughKeyboard", PageGeneral, "穿透模式下接管键盘与 Esc", "Take keyboard focus in pass-through",
                nameof(DeckSettings.ClickThroughKeyboard), s => s.ClickThroughKeyboard, (s, v) => s.ClickThroughKeyboard = v,
                level: SettingLevel.Expert,
                descZh: "避免穿透时抢走游戏键盘输入，按需开启接管", descEn: "Allow keyboard input and Esc on shortcut-opened panels during pass-through",
                kwZh: ["穿透键盘", "游戏按键"], kwEn: ["pass-through keyboard"],
                isReachable: s => s.ClickThrough && s.ClickThroughPanel, fallbackAnchorId: "general.compat.clickThrough"),

            Prop("general.compat.windowCapture", PageGeneral, "允许录屏与截图捕获", "Allow screen capture",
                nameof(DeckSettings.WindowCapture), s => s.WindowCapture, (s, v) => s.WindowCapture = v,
                level: SettingLevel.Advanced,
                descZh: "开启后 OBS、录屏与截图工具可以拍到 BrimDeck 面板", descEn: "Include BrimDeck in screenshots and screen recordings (OBS)",
                kwZh: ["截图", "录屏", "OBS", "黑屏", "防截屏", "共享屏幕"], kwEn: ["obs", "screenshot", "recording", "capture", "privacy"]),

            // =========================================================================
            // 2. HOTKEYS (PageHotkeys = 11)
            // =========================================================================
            Prop("hotkeys.panel.hide", PageHotkeys, "隐藏/显示灵动岛快捷键", "Hide / show panel shortcut",
                nameof(DeckSettings.HideHotkey), s => s.HideHotkey, (s, v) => s.HideHotkey = v,
                kind: SettingControlKind.Hotkey, kwZh: ["快捷键", "热键", "隐藏面板"], kwEn: ["hotkey", "shortcut", "hide"]),
            Prop("hotkeys.panel.expand", PageHotkeys, "展开/收起面板快捷键", "Expand / collapse shortcut",
                nameof(DeckSettings.ExpandHotkey), s => s.ExpandHotkey, (s, v) => s.ExpandHotkey = v,
                kind: SettingControlKind.Hotkey, kwZh: ["快捷键", "展开面板"], kwEn: ["hotkey", "expand", "toggle"]),
            Prop("hotkeys.panel.pinExpand", PageHotkeys, "展开并固定/收起面板快捷键", "Expand and pin / collapse shortcut",
                nameof(DeckSettings.PinExpandHotkey), s => s.PinExpandHotkey, (s, v) => s.PinExpandHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced,
                descZh: "展开后保持固定，鼠标移开或点击他处不收起，再按一次收起", descEn: "Keep the expanded panel open until pressed again",
                kwZh: ["展开固定", "固定面板", "常驻展开", "pin"], kwEn: ["pin expand", "keep open", "pin"]),
            Prop("hotkeys.pages.next", PageHotkeys, "下一个页面快捷键", "Next page shortcut",
                nameof(DeckSettings.NextPageHotkey), s => s.NextPageHotkey, (s, v) => s.NextPageHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced,
                descZh: "面板展开时按顺序切换到下一个页面", descEn: "Cycle to the next shown page while expanded",
                kwZh: ["下一页", "切换页面", "循环切页"], kwEn: ["next page", "cycle page"]),
            Prop("hotkeys.pages.previous", PageHotkeys, "上一个页面快捷键", "Previous page shortcut",
                nameof(DeckSettings.PreviousPageHotkey), s => s.PreviousPageHotkey, (s, v) => s.PreviousPageHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced,
                descZh: "面板展开时按顺序切换到上一个页面", descEn: "Cycle to the previous shown page while expanded",
                kwZh: ["上一页", "切换页面", "循环切页"], kwEn: ["previous page", "prev page", "cycle page"]),
            Prop("hotkeys.panel.openSettings", PageHotkeys, "打开设置快捷键", "Open settings shortcut",
                nameof(DeckSettings.SettingsHotkey), s => s.SettingsHotkey, (s, v) => s.SettingsHotkey = v,
                kind: SettingControlKind.Hotkey, kwZh: ["打开设置", "快捷键"], kwEn: ["settings hotkey"]),
            Prop("hotkeys.panel.clickThrough", PageHotkeys, "切换鼠标穿透快捷键", "Toggle pass-through shortcut",
                nameof(DeckSettings.ClickThroughHotkey), s => s.ClickThroughHotkey, (s, v) => s.ClickThroughHotkey = v,
                kind: SettingControlKind.Hotkey, kwZh: ["穿透快捷键"], kwEn: ["click-through hotkey"]),
            Prop("hotkeys.panel.holdClickThrough", PageHotkeys, "按住临时穿透快捷键", "Hold pass-through shortcut",
                nameof(DeckSettings.HoldClickThroughHotkey), s => s.HoldClickThroughHotkey, (s, v) => s.HoldClickThroughHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["按住穿透"], kwEn: ["hold pass-through"]),
            Prop("hotkeys.panel.cycleStyle", PageHotkeys, "切换收起样式快捷键", "Cycle collapsed style shortcut",
                nameof(DeckSettings.CycleStyleHotkey), s => s.CycleStyleHotkey, (s, v) => s.CycleStyleHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["切换刘海胶囊"], kwEn: ["cycle style"]),
            Prop("hotkeys.panel.lineStyle", PageHotkeys, "切换指示条样式快捷键", "Toggle indicator style shortcut",
                nameof(DeckSettings.LineStyleHotkey), s => s.LineStyleHotkey, (s, v) => s.LineStyleHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["指示条快捷键"], kwEn: ["indicator hotkey"]),
            Prop("hotkeys.panel.move", PageHotkeys, "移动面板位置快捷键", "Move panel shortcut",
                nameof(DeckSettings.MoveHotkey), s => s.MoveHotkey, (s, v) => s.MoveHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["移动位置"], kwEn: ["move hotkey"]),
            Prop("hotkeys.panel.resize", PageHotkeys, "调整面板大小快捷键", "Resize panel shortcut",
                nameof(DeckSettings.ResizeHotkey), s => s.ResizeHotkey, (s, v) => s.ResizeHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["调整大小"], kwEn: ["resize hotkey"]),
            Prop("hotkeys.panel.refresh", PageHotkeys, "刷新数据快捷键", "Refresh data shortcut",
                nameof(DeckSettings.RefreshHotkey), s => s.RefreshHotkey, (s, v) => s.RefreshHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["手动刷新"], kwEn: ["refresh hotkey"]),
            Prop("hotkeys.panel.nextProfile", PageHotkeys, "切换下一个配置档快捷键", "Next profile shortcut",
                nameof(DeckSettings.NextProfileHotkey), s => s.NextProfileHotkey, (s, v) => s.NextProfileHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["切换配置"], kwEn: ["next profile"]),
            Prop("hotkeys.panel.notices", PageHotkeys, "打开/静音通知快捷键", "Notices shortcut",
                nameof(DeckSettings.NoticeHotkey), s => s.NoticeHotkey, (s, v) => s.NoticeHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["通知快捷键"], kwEn: ["notice hotkey"]),
            Prop("hotkeys.panel.releaseMemory", PageHotkeys, "回收内存快捷键", "Free memory shortcut",
                nameof(DeckSettings.ReleaseMemoryHotkey), s => s.ReleaseMemoryHotkey, (s, v) => s.ReleaseMemoryHotkey = v,
                kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced, kwZh: ["回收内存", "释放内存", "清理内存"], kwEn: ["free memory", "release memory", "gc"]),
            GroupEntry("hotkeys.pages.jump", PageHotkeys, "切换页面快捷键（1–10）", "Page jump shortcuts (1–10)",
                [
                    nameof(DeckSettings.Page1Hotkey), nameof(DeckSettings.Page2Hotkey), nameof(DeckSettings.Page3Hotkey),
                    nameof(DeckSettings.Page4Hotkey), nameof(DeckSettings.Page5Hotkey), nameof(DeckSettings.Page6Hotkey),
                    nameof(DeckSettings.Page7Hotkey), nameof(DeckSettings.Page8Hotkey), nameof(DeckSettings.Page9Hotkey),
                    nameof(DeckSettings.Page10Hotkey)
                ], kind: SettingControlKind.Hotkey, level: SettingLevel.Advanced,
                descZh: "直接跳转到第 1 至第 10 个展开页面", descEn: "Jump directly to expanded pages 1 through 10",
                kwZh: ["页面快捷键", "切换页面", "直达页面"], kwEn: ["page shortcuts", "switch page"],
                isModified: s => s.Page1Hotkey.Length > 0 || s.Page2Hotkey.Length > 0 || s.Page3Hotkey.Length > 0 || s.Page4Hotkey.Length > 0
                    || s.Page5Hotkey.Length > 0 || s.Page6Hotkey.Length > 0 || s.Page7Hotkey.Length > 0 || s.Page8Hotkey.Length > 0
                    || s.Page9Hotkey.Length > 0 || s.Page10Hotkey.Length > 0,
                reset: (s, _) =>
                {
                    s.Page1Hotkey = s.Page2Hotkey = s.Page3Hotkey = s.Page4Hotkey = s.Page5Hotkey = "";
                    s.Page6Hotkey = s.Page7Hotkey = s.Page8Hotkey = s.Page9Hotkey = s.Page10Hotkey = "";
                }),

            // =========================================================================
            // 3. DISPLAYS, PROFILES & BACKUP (PageProfiles = 16)
            // =========================================================================
            GroupEntry("profiles.manage.list", PageProfiles, "多配置档管理", "Profiles",
                [nameof(DeckSettings.Profiles)], kind: SettingControlKind.List,
                descZh: "创建、重命名、复制和切换多套外观与页面配置档", descEn: "Create, rename, duplicate, and switch panel profiles",
                kwZh: ["配置档", "多配置", "场景配置", "方案切换"], kwEn: ["profiles", "presets", "workspace"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.Profiles.Count > 1),

            GroupEntry("profiles.display.placement", PageProfiles, "多显示器显示位置", "Display placement",
                [nameof(DeckSettings.Display), nameof(DeckSettings.DisplayMonitors)], kind: SettingControlKind.Composite,
                descZh: "选择仅主屏显示或为每台副屏分别绑定配置档", descEn: "Show on primary monitor or assign profiles per display",
                kwZh: ["显示器", "副屏", "双屏", "多屏", "屏幕"], kwEn: ["monitor", "display", "multi-monitor", "secondary screen"],
                resetPolicy: ResetPolicy.UserDataNeverReset,
                isModified: s => s.Display != DisplayPlacement.Primary || s.DisplayMonitors.Count > 0),

            GroupEntry("profiles.rules.autoSwitch", PageProfiles, "按应用自动切换配置档", "Auto-switch profile rules",
                [nameof(DeckSettings.ProfileRules)], kind: SettingControlKind.List, level: SettingLevel.Advanced,
                descZh: "特定应用运行或位于前台时自动切换配置档或开启穿透", descEn: "Automatically switch profiles or enable pass-through for specific apps",
                kwZh: ["自动切换", "应用规则", "场景联动"], kwEn: ["auto switch", "profile rules"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.ProfileRules.Count > 0),

            GroupEntry("profiles.backup.exportImport", PageProfiles, "备份、导出与恢复配置", "Backup, export & import",
                [], kind: SettingControlKind.Action, backing: BackingKind.SystemAction, scope: SettingScope.System,
                descZh: "导出或导入 .brimbackup 完整配置包、打开数据目录", descEn: "Export or import .brimbackup archive and open the data folder",
                kwZh: ["备份", "导出", "导入", "恢复", "迁移", "数据目录", "settings.json"], kwEn: ["backup", "export", "import", "restore", "data folder"],
                resetPolicy: ResetPolicy.UserDataNeverReset),

            // =========================================================================
            // 4. PANEL THEME & TRANSPARENCY (PageTheme = 8)
            // =========================================================================
            Prop("appearance.theme.panel", PageTheme, "面板主题", "Panel theme",
                nameof(DeckSettings.PanelTheme), s => s.PanelTheme, (s, v) => s.PanelTheme = v,
                kind: SettingControlKind.Choice,
                descZh: "在 13 款内置主题（含液态玻璃、像素、赛博朋克等）与自定义主题间切换", descEn: "Switch between built-in themes (Liquid Glass, Pixel, Cyberpunk, etc.) and custom themes",
                kwZh: ["主题", "皮肤", "液态玻璃", "玻璃", "赛博朋克", "像素", "深色", "浅色", "自定义主题"],
                kwEn: ["theme", "skin", "liquid glass", "cyberpunk", "dracula", "pixel", "custom theme"],
                applyEffect: ApplyEffect.PanelThemeSwitch,
                reset: (s, def) =>
                {
                    var prev = PanelThemes.Resolve(PanelThemes.Find(s.PanelTheme, true, []));
                    var next = PanelThemes.Resolve(PanelThemes.Find(def.PanelTheme, true, []));
                    PanelThemes.SwitchTheme(s, s.PanelTheme, prev, def.PanelTheme, next);
                }),

            Prop("appearance.theme.daylight", PageTheme, "主题日夜切换时段", "Theme daylight schedule",
                nameof(DeckSettings.ThemeDaylight), s => s.ThemeDaylight, (s, v) => s.ThemeDaylight = v,
                kind: SettingControlKind.Choice, level: SettingLevel.Advanced,
                descZh: "支持跟随 Windows 深浅模式或自定义日出/日落切换时间", descEn: "Follow Windows dark/light mode or set custom day/night hours",
                kwZh: ["日夜切换", "白天时段", "夜间主题", "黄昏"], kwEn: ["daylight", "night mode", "dusk", "schedule"]),

            Prop("appearance.transparency.glass", PageTheme, "液态玻璃清透度", "Liquid glass clarity",
                nameof(DeckSettings.GlassTransparency), s => s.GlassTransparency, (s, v) => s.GlassTransparency = v,
                kind: SettingControlKind.Slider, level: SettingLevel.Advanced,
                descZh: "调节液态玻璃主题的通透与磨砂平衡", descEn: "Adjust clarity vs frosting on the Liquid Glass theme",
                kwZh: ["清透度", "磨砂", "毛玻璃", "液态玻璃"], kwEn: ["glass clarity", "acrylic", "blur", "frost"],
                isReachable: s => PanelThemes.NormalizeId(s.PanelTheme) is PanelThemes.GlassAuto or PanelThemes.GlassDark or PanelThemes.GlassLight,
                fallbackAnchorId: "appearance.theme.panel"),

            GroupEntry("appearance.theme.editor", PageTheme, "自定义主题颜色、效果与动效", "Custom theme editor (colors, effects & motion)",
                [], kind: SettingControlKind.Editor, level: SettingLevel.Expert, backing: BackingKind.ThemeDraft,
                scope: SettingScope.ThemeDraft, disclosureGroup: "theme-advanced",
                descZh: "编辑当前主题调色板、扫描线/阴影/像素效果与悬停/按压/焦点动效并另存为自定义主题",
                descEn: "Customize theme palette tokens, visual effects, and hover/press/focus motion styles",
                kwZh: ["主题编辑器", "调色", "描线", "像素", "悬停动效", "按压动效", "键盘焦点", "自定义颜色"],
                kwEn: ["theme editor", "palette", "motion", "press", "focus", "hover", "pixel", "effects"],
                resetPolicy: ResetPolicy.UserDataNeverReset),

            // =========================================================================
            // 5. COLLAPSED APPEARANCE (PageCollapsed = 1)
            // =========================================================================
            Prop("appearance.collapsed.style", PageCollapsed, "收起样式", "Collapsed style",
                nameof(DeckSettings.Style), s => s.Style, (s, v) => s.Style = v,
                kind: SettingControlKind.Choice,
                descZh: "在刘海、胶囊、指示条三种收起形态间切换", descEn: "Choose Notch, Capsule, or Indicator collapsed style",
                kwZh: ["刘海", "胶囊", "指示条", "形态", "灵动岛样式"], kwEn: ["notch", "capsule", "indicator", "pill", "bar"]),

            Prop("appearance.collapsed.gripDoubleClick", PageCollapsed, "双击两端把手动作", "Double-click grip action",
                nameof(DeckSettings.GripDoubleClick), s => s.GripDoubleClick, (s, v) => s.GripDoubleClick = v,
                kind: SettingControlKind.Choice, level: SettingLevel.Advanced,
                descZh: "双击收起栏左右两端时切换自适应宽度、进入移动或关闭", descEn: "Choose what double-clicking the collapsed grips does",
                kwZh: ["双击把手", "两端把手", "快速移动"], kwEn: ["double click", "grip", "handle"]),

            GroupEntry("appearance.collapsed.parts", PageCollapsed, "收起栏显示内容与排序", "Collapsed parts & order",
                [
                    nameof(DeckSettings.NotchOrder), nameof(DeckSettings.CapsuleOrder),
                    nameof(DeckSettings.NotchSummary), nameof(DeckSettings.CapsuleSummary),
                    nameof(DeckSettings.NotchMusic), nameof(DeckSettings.CapsuleMusic),
                    nameof(DeckSettings.NotchEqualizer), nameof(DeckSettings.CapsuleEqualizer),
                    nameof(DeckSettings.NotchClock), nameof(DeckSettings.CapsuleClock),
                    nameof(DeckSettings.NotchTransfer), nameof(DeckSettings.CapsuleTransfer),
                    nameof(DeckSettings.NotchMonitor), nameof(DeckSettings.CapsuleMonitor),
                    nameof(DeckSettings.NotchWeather), nameof(DeckSettings.CapsuleWeather),
                    nameof(DeckSettings.NotchDevices), nameof(DeckSettings.CapsuleDevices),
                    nameof(DeckSettings.NotchNotices), nameof(DeckSettings.CapsuleNotices),
                    nameof(DeckSettings.NotchAgenda), nameof(DeckSettings.CapsuleAgenda)
                ], kind: SettingControlKind.Composite,
                descZh: "勾选并拖拽排列刘海或胶囊上显示的配额环、音乐、时钟、天气、监控、通知等部件",
                descEn: "Choose and drag-reorder parts shown on the Notch or Capsule",
                kwZh: ["收起部件", "收起排序", "配额环", "律动条", "时钟", "天气角标", "监控读数"],
                kwEn: ["collapsed parts", "order", "widgets", "clock", "rings", "equalizer"],
                isModified: s => !SequenceEquals(s.NotchOrder, DefaultSettings.NotchOrder)
                    || !SequenceEquals(s.CapsuleOrder, DefaultSettings.CapsuleOrder)
                    || s.NotchSummary != DefaultSettings.NotchSummary || s.CapsuleSummary != DefaultSettings.CapsuleSummary
                    || s.NotchMusic != DefaultSettings.NotchMusic || s.CapsuleMusic != DefaultSettings.CapsuleMusic
                    || s.NotchEqualizer != DefaultSettings.NotchEqualizer || s.CapsuleEqualizer != DefaultSettings.CapsuleEqualizer
                    || s.NotchClock != DefaultSettings.NotchClock || s.CapsuleClock != DefaultSettings.CapsuleClock
                    || s.NotchTransfer != DefaultSettings.NotchTransfer || s.CapsuleTransfer != DefaultSettings.CapsuleTransfer
                    || s.NotchMonitor != DefaultSettings.NotchMonitor || s.CapsuleMonitor != DefaultSettings.CapsuleMonitor
                    || s.NotchWeather != DefaultSettings.NotchWeather || s.CapsuleWeather != DefaultSettings.CapsuleWeather
                    || s.NotchDevices != DefaultSettings.NotchDevices || s.CapsuleDevices != DefaultSettings.CapsuleDevices
                    || s.NotchNotices != DefaultSettings.NotchNotices || s.CapsuleNotices != DefaultSettings.CapsuleNotices
                    || s.NotchAgenda != DefaultSettings.NotchAgenda || s.CapsuleAgenda != DefaultSettings.CapsuleAgenda,
                reset: (s, def) =>
                {
                    s.NotchOrder = [.. def.NotchOrder]; s.CapsuleOrder = [.. def.CapsuleOrder];
                    s.NotchSummary = def.NotchSummary; s.CapsuleSummary = def.CapsuleSummary;
                    s.NotchMusic = def.NotchMusic; s.CapsuleMusic = def.CapsuleMusic;
                    s.NotchEqualizer = def.NotchEqualizer; s.CapsuleEqualizer = def.CapsuleEqualizer;
                    s.NotchClock = def.NotchClock; s.CapsuleClock = def.CapsuleClock;
                    s.NotchTransfer = def.NotchTransfer; s.CapsuleTransfer = def.CapsuleTransfer;
                    s.NotchMonitor = def.NotchMonitor; s.CapsuleMonitor = def.CapsuleMonitor;
                    s.NotchWeather = def.NotchWeather; s.CapsuleWeather = def.CapsuleWeather;
                    s.NotchDevices = def.NotchDevices; s.CapsuleDevices = def.CapsuleDevices;
                    s.NotchNotices = def.NotchNotices; s.CapsuleNotices = def.CapsuleNotices;
                    s.NotchAgenda = def.NotchAgenda; s.CapsuleAgenda = def.CapsuleAgenda;
                }),

            GroupEntry("appearance.collapsed.size", PageCollapsed, "收起栏尺寸、停靠边与位置", "Collapsed size, edge & position",
                [
                    nameof(DeckSettings.NotchAutoWidth), nameof(DeckSettings.CapsuleAutoWidth),
                    nameof(DeckSettings.NotchWidth), nameof(DeckSettings.NotchHeight), nameof(DeckSettings.NotchOffsetX),
                    nameof(DeckSettings.NotchEdge), nameof(DeckSettings.NotchAnchor),
                    nameof(DeckSettings.CapsuleWidth), nameof(DeckSettings.CapsuleHeight), nameof(DeckSettings.CapsuleOffsetX), nameof(DeckSettings.CapsuleTop),
                    nameof(DeckSettings.LineLength), nameof(DeckSettings.LineThickness), nameof(DeckSettings.LineTop), nameof(DeckSettings.LineOffsetX),
                    nameof(DeckSettings.LineEdge), nameof(DeckSettings.LineAnchor), nameof(DeckSettings.LineOpens)
                ], kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                descZh: "设置刘海/胶囊/指示条的自适应宽度、宽高、偏移、停靠边缘与指示条展开方式",
                descEn: "Configure auto-width, dimensions, offset, docking edge, and indicator behavior",
                kwZh: ["宽", "高", "偏移", "停靠", "底边", "侧边", "任务栏", "自适应宽度", "指示条展开"],
                kwEn: ["width", "height", "offset", "edge", "dock", "auto width", "taskbar"],
                isModified: s => s.NotchAutoWidth != DefaultSettings.NotchAutoWidth || s.CapsuleAutoWidth != DefaultSettings.CapsuleAutoWidth
                    || !Near(s.NotchWidth, DefaultSettings.NotchWidth) || !Near(s.NotchHeight, DefaultSettings.NotchHeight) || !Near(s.NotchOffsetX, DefaultSettings.NotchOffsetX)
                    || s.NotchEdge != DefaultSettings.NotchEdge || s.NotchAnchor != DefaultSettings.NotchAnchor
                    || !Near(s.CapsuleWidth, DefaultSettings.CapsuleWidth) || !Near(s.CapsuleHeight, DefaultSettings.CapsuleHeight)
                    || !Near(s.CapsuleOffsetX, DefaultSettings.CapsuleOffsetX) || !Near(s.CapsuleTop, DefaultSettings.CapsuleTop)
                    || !Near(s.LineLength, DefaultSettings.LineLength) || !Near(s.LineThickness, DefaultSettings.LineThickness)
                    || !Near(s.LineTop, DefaultSettings.LineTop) || !Near(s.LineOffsetX, DefaultSettings.LineOffsetX)
                    || s.LineEdge != DefaultSettings.LineEdge || s.LineAnchor != DefaultSettings.LineAnchor || s.LineOpens != DefaultSettings.LineOpens,
                reset: (s, def) =>
                {
                    s.NotchAutoWidth = def.NotchAutoWidth; s.CapsuleAutoWidth = def.CapsuleAutoWidth;
                    s.NotchWidth = def.NotchWidth; s.NotchHeight = def.NotchHeight; s.NotchOffsetX = def.NotchOffsetX;
                    s.NotchEdge = def.NotchEdge; s.NotchAnchor = def.NotchAnchor;
                    s.CapsuleWidth = def.CapsuleWidth; s.CapsuleHeight = def.CapsuleHeight; s.CapsuleOffsetX = def.CapsuleOffsetX; s.CapsuleTop = def.CapsuleTop;
                    s.LineLength = def.LineLength; s.LineThickness = def.LineThickness; s.LineTop = def.LineTop; s.LineOffsetX = def.LineOffsetX;
                    s.LineEdge = def.LineEdge; s.LineAnchor = def.LineAnchor; s.LineOpens = def.LineOpens;
                }),

            GroupEntry("appearance.collapsed.clock", PageCollapsed, "时钟样式、配色与日期", "Clock style, color & date",
                [
                    nameof(DeckSettings.ClockStyle), nameof(DeckSettings.ClockColor), nameof(DeckSettings.ClockCustomColor),
                    nameof(DeckSettings.ClockGradient), nameof(DeckSettings.Clock24Hour), nameof(DeckSettings.ClockSeconds),
                    nameof(DeckSettings.ClockDate), nameof(DeckSettings.ClockDatePosition), nameof(DeckSettings.ClockDateFormat), nameof(DeckSettings.ClockWeekday)
                ], kind: SettingControlKind.Composite,
                descZh: "自定义收起时钟字体样式、渐变/纯色、24 小时制、秒数与日期星期显示",
                descEn: "Customize collapsed clock face, gradient/color, 24h format, seconds, and date/weekday",
                kwZh: ["时钟", "时间", "日期", "星期", "24小时", "秒", "渐变色", "像素时钟"],
                kwEn: ["clock", "time", "date", "weekday", "seconds", "24-hour", "gradient"],
                isModified: s => s.ClockStyle != DefaultSettings.ClockStyle || s.ClockColor != DefaultSettings.ClockColor
                    || s.Clock24Hour != DefaultSettings.Clock24Hour || s.ClockSeconds != DefaultSettings.ClockSeconds
                    || s.ClockDate != DefaultSettings.ClockDate || s.ClockDatePosition != DefaultSettings.ClockDatePosition
                    || s.ClockDateFormat != DefaultSettings.ClockDateFormat || s.ClockWeekday != DefaultSettings.ClockWeekday,
                reset: (s, def) =>
                {
                    s.ClockStyle = def.ClockStyle; s.ClockColor = def.ClockColor; s.ClockCustomColor = def.ClockCustomColor;
                    s.ClockGradient = [.. def.ClockGradient]; s.Clock24Hour = def.Clock24Hour; s.ClockSeconds = def.ClockSeconds;
                    s.ClockDate = def.ClockDate; s.ClockDatePosition = def.ClockDatePosition; s.ClockDateFormat = def.ClockDateFormat; s.ClockWeekday = def.ClockWeekday;
                }),

            Prop("appearance.collapsed.equalizerAlways", PageMusicStyle, "无播放时保留音乐律动", "Keep equalizer when idle",
                nameof(DeckSettings.EqualizerAlways), s => s.EqualizerAlways, (s, v) => s.EqualizerAlways = v,
                level: SettingLevel.Advanced, kwZh: ["常驻律动", "音乐条"], kwEn: ["equalizer always"]),
            Prop("appearance.collapsed.equalizerBars", PageMusicStyle, "收起律动条柱数", "Collapsed equalizer bars",
                nameof(DeckSettings.EqualizerBars), s => s.EqualizerBars, (s, v) => s.EqualizerBars = v,
                kind: SettingControlKind.Slider, level: SettingLevel.Advanced, kwZh: ["律动柱数"], kwEn: ["equalizer bars"]),
            GroupEntry("appearance.collapsed.equalizerColor", PageMusicStyle, "律动条颜色", "Equalizer color",
                [nameof(DeckSettings.EqualizerColor), nameof(DeckSettings.EqualizerCustomColor)],
                kind: SettingControlKind.Color, level: SettingLevel.Advanced,
                kwZh: ["律动颜色", "封面取色"], kwEn: ["equalizer color", "cover color"],
                isModified: s => s.EqualizerColor != DefaultSettings.EqualizerColor
                    || (s.EqualizerColor == ClockColor.Custom && !string.Equals(s.EqualizerCustomColor, DefaultSettings.EqualizerCustomColor, StringComparison.OrdinalIgnoreCase)),
                reset: (s, def) => { s.EqualizerColor = def.EqualizerColor; s.EqualizerCustomColor = def.EqualizerCustomColor; }),

            // =========================================================================
            // 6. EXPANDED APPEARANCE & PAGES (PageExpanded = 2)
            // =========================================================================
            GroupEntry("appearance.expanded.pages", PageExpanded, "展开页面开关、排序与尺寸", "Expanded pages, order & dimensions",
                [
                    nameof(DeckSettings.PageOrder),
                    nameof(DeckSettings.UsagePage), nameof(DeckSettings.Width), nameof(DeckSettings.Height), nameof(DeckSettings.QuickSize),
                    nameof(DeckSettings.MusicPage), nameof(DeckSettings.MusicWidth), nameof(DeckSettings.MusicHeight),
                    nameof(DeckSettings.MonitorPage), nameof(DeckSettings.MonitorWidth), nameof(DeckSettings.MonitorHeight),
                    nameof(DeckSettings.ClipboardPage), nameof(DeckSettings.ClipboardWidth), nameof(DeckSettings.ClipboardHeight),
                    nameof(DeckSettings.DevicesPage), nameof(DeckSettings.DevicesWidth), nameof(DeckSettings.DevicesHeight),
                    nameof(DeckSettings.WeatherPage), nameof(DeckSettings.WeatherWidth), nameof(DeckSettings.WeatherHeight),
                    nameof(DeckSettings.WeatherDotWidth), nameof(DeckSettings.WeatherDotHeight),
                    nameof(DeckSettings.AgendaPage), nameof(DeckSettings.AgendaWidth), nameof(DeckSettings.AgendaHeight),
                    nameof(DeckSettings.NoticesPage), nameof(DeckSettings.NoticesWidth), nameof(DeckSettings.NoticesHeight),
                    nameof(DeckSettings.NoticeListCollapsed),
                    nameof(DeckSettings.ActivityPage), nameof(DeckSettings.ActivityWidth), nameof(DeckSettings.ActivityHeight)
                ], kind: SettingControlKind.Composite,
                descZh: "开关各功能展开页面、拖拽调整标签页顺序并为每页设置独立宽高",
                descEn: "Enable/disable expanded pages, drag-reorder tabs, and set per-page dimensions",
                kwZh: ["页面开关", "页面排序", "面板宽度", "面板高度", "展开尺寸", "隐藏页面"],
                kwEn: ["pages", "tabs", "order", "width", "height", "size"],
                isModified: s => !SequenceEquals(s.PageOrder, DefaultSettings.PageOrder)
                    || s.UsagePage != DefaultSettings.UsagePage || s.MusicPage != DefaultSettings.MusicPage
                    || s.MonitorPage != DefaultSettings.MonitorPage || s.ClipboardPage != DefaultSettings.ClipboardPage
                    || s.DevicesPage != DefaultSettings.DevicesPage || s.WeatherPage != DefaultSettings.WeatherPage
                    || s.AgendaPage != DefaultSettings.AgendaPage || s.NoticesPage != DefaultSettings.NoticesPage
                    || s.NoticeListCollapsed != DefaultSettings.NoticeListCollapsed
                    || s.ActivityPage != DefaultSettings.ActivityPage
                    || !Near(s.Width, Math.Max(DefaultSettings.Width, s.MinimumWidth)) || !Near(s.Height, DefaultSettings.Height)
                    || !Near(s.MusicWidth, DefaultSettings.MusicWidth) || !Near(s.MusicHeight, DefaultSettings.MusicHeight)
                    || !Near(s.MonitorWidth, DefaultSettings.MonitorWidth) || !Near(s.MonitorHeight, DefaultSettings.MonitorHeight)
                    || !Near(s.ClipboardWidth, DefaultSettings.ClipboardWidth) || !Near(s.ClipboardHeight, DefaultSettings.ClipboardHeight)
                    || !Near(s.DevicesWidth, DefaultSettings.DevicesWidth) || !Near(s.DevicesHeight, DefaultSettings.DevicesHeight)
                    || !Near(s.WeatherWidth, DefaultSettings.WeatherWidth) || !Near(s.WeatherHeight, DefaultSettings.WeatherHeight)
                    || !Near(s.WeatherDotWidth, DefaultSettings.WeatherDotWidth) || !Near(s.WeatherDotHeight, DefaultSettings.WeatherDotHeight)
                    || !Near(s.AgendaWidth, DefaultSettings.AgendaWidth) || !Near(s.AgendaHeight, DefaultSettings.AgendaHeight)
                    || !Near(s.NoticesWidth, DefaultSettings.NoticesWidth) || !Near(s.NoticesHeight, DefaultSettings.NoticesHeight)
                    || !Near(s.ActivityWidth, DefaultSettings.ActivityWidth) || !Near(s.ActivityHeight, DefaultSettings.ActivityHeight),
                reset: (s, def) =>
                {
                    s.PageOrder = [.. def.PageOrder];
                    s.UsagePage = def.UsagePage; s.Width = Math.Max(def.Width, s.MinimumWidth); s.Height = def.Height; s.QuickSize = def.QuickSize;
                    s.MusicPage = def.MusicPage; s.MusicWidth = def.MusicWidth; s.MusicHeight = def.MusicHeight;
                    s.MonitorPage = def.MonitorPage; s.MonitorWidth = def.MonitorWidth; s.MonitorHeight = def.MonitorHeight;
                    s.ClipboardPage = def.ClipboardPage; s.ClipboardWidth = def.ClipboardWidth; s.ClipboardHeight = def.ClipboardHeight;
                    s.DevicesPage = def.DevicesPage; s.DevicesWidth = def.DevicesWidth; s.DevicesHeight = def.DevicesHeight;
                    s.WeatherPage = def.WeatherPage; s.WeatherWidth = def.WeatherWidth; s.WeatherHeight = def.WeatherHeight;
                    s.WeatherDotWidth = def.WeatherDotWidth; s.WeatherDotHeight = def.WeatherDotHeight;
                    s.AgendaPage = def.AgendaPage; s.AgendaWidth = def.AgendaWidth; s.AgendaHeight = def.AgendaHeight;
                    s.NoticesPage = def.NoticesPage; s.NoticesWidth = def.NoticesWidth; s.NoticesHeight = def.NoticesHeight;
                    s.NoticeListCollapsed = def.NoticeListCollapsed;
                    s.ActivityPage = def.ActivityPage; s.ActivityWidth = def.ActivityWidth; s.ActivityHeight = def.ActivityHeight;
                }),

            Prop("appearance.expanded.defaultPage", PageExpanded, "展开时默认打开页面", "Default expanded page",
                nameof(DeckSettings.DefaultPage), s => s.DefaultPage, (s, v) => s.DefaultPage = v,
                kind: SettingControlKind.Choice, kwZh: ["默认页", "上次页面"], kwEn: ["default page", "start tab"]),
            Prop("appearance.expanded.rightClickSettings", PageExpanded, "右键展开面板打开设置", "Right-click panel to open settings",
                nameof(DeckSettings.RightClickSettings), s => s.RightClickSettings, (s, v) => s.RightClickSettings = v,
                level: SettingLevel.Advanced, kwZh: ["右键设置"], kwEn: ["right click"]),
            Prop("appearance.expanded.panelHandles", PageExpanded, "展开面板调整把手", "Expanded panel handles",
                nameof(DeckSettings.PanelHandles), s => s.PanelHandles, (s, v) => s.PanelHandles = v,
                level: SettingLevel.Advanced,
                descZh: "靠近展开面板边缘或顶部中间时显示拖拽缩放与移动把手",
                descEn: "Show resize and move handles near the edges of the expanded panel",
                kwZh: ["面板把手", "拖拽大小", "移动把手"], kwEn: ["panel handles", "resize handles", "drag"]),
            Prop("appearance.expanded.mouseWheel", PageExpanded, "滚轮操作", "Mouse wheel action",
                nameof(DeckSettings.MouseWheel), s => s.MouseWheel, (s, v) => s.MouseWheel = v,
                kind: SettingControlKind.Choice, kwZh: ["滚轮切页", "滚轮调音量"], kwEn: ["scroll wheel", "volume", "switch pages"]),
            Prop("appearance.expanded.expandAtPointer", PageExpanded, "展开面板跟随指针位置", "Expand at pointer position",
                nameof(DeckSettings.ExpandAtPointer), s => s.ExpandAtPointer, (s, v) => s.ExpandAtPointer = v,
                level: SettingLevel.Advanced, kwZh: ["跟随鼠标展开"], kwEn: ["pointer position"]),

            // =========================================================================
            // 7. AI QUOTAS, MODEL PRICES & ACTIVITY (Pages 3, 4, 25)
            // =========================================================================
            Prop("ai.quotas.alerts", PageUsage, "配额预警提醒", "Quota alerts",
                nameof(DeckSettings.QuotaAlerts), s => s.QuotaAlerts, (s, v) => s.QuotaAlerts = v,
                descZh: "AI 额度接近上限或重置时发出提醒", descEn: "Alert when AI usage approaches limits",
                kwZh: ["配额提醒", "额度警告"], kwEn: ["quota alert", "limit warning"]),
            Prop("ai.quotas.autoSync", PageUsage, "自动同步 AI 用量", "Auto-sync AI usage",
                nameof(DeckSettings.UsageAutoSync), s => s.UsageAutoSync, (s, v) => s.UsageAutoSync = v,
                descZh: "定期刷新各 AI 工具的本地日志与在线额度", descEn: "Automatically refresh local logs and online AI quotas",
                kwZh: ["自动刷新", "用量同步"], kwEn: ["auto sync", "refresh usage"]),
            Prop("ai.quotas.includeWsl", PageUsage, "读取 WSL 中的 AI 用量", "Include WSL AI usage",
                nameof(DeckSettings.IncludeWsl), s => s.IncludeWsl, (s, v) => s.IncludeWsl = v,
                level: SettingLevel.Advanced,
                descZh: "扫描 WSL 发行版中的 Claude/Codex 会话用量", descEn: "Include Claude/Codex usage logs from WSL distros",
                kwZh: ["WSL", "Linux", "子系统用量"], kwEn: ["wsl", "linux", "ubuntu"]),
            Prop("ai.quotas.ringStyle", PageUsage, "收起配额环样式", "Quota ring style",
                nameof(DeckSettings.QuotaRingStyle), s => s.QuotaRingStyle, (s, v) => s.QuotaRingStyle = v,
                kind: SettingControlKind.Choice, kwZh: ["配额环", "嵌套环", "单环"], kwEn: ["quota ring", "nested", "single"]),
            Prop("ai.quotas.ringRemaining", PageUsage, "配额环显示剩余量", "Show remaining in quota rings",
                nameof(DeckSettings.QuotaRingRemaining), s => s.QuotaRingRemaining, (s, v) => s.QuotaRingRemaining = v,
                level: SettingLevel.Advanced, kwZh: ["剩余额度", "倒扣"], kwEn: ["remaining", "countdown"]),
            Prop("ai.quotas.ringLetters", PageUsage, "配额环内显示首字母", "Show app initial inside quota rings",
                nameof(DeckSettings.QuotaRingLetters), s => s.QuotaRingLetters, (s, v) => s.QuotaRingLetters = v,
                level: SettingLevel.Advanced, kwZh: ["首字母", "环内字母"], kwEn: ["letters", "initials"],
                isReachable: s => s.ShowsQuotaRings, fallbackAnchorId: "ai.quotas.ringStyle"),
            GroupEntry("ai.quotas.ringDetails", PageUsage, "配额环旁显示文字（名称/说明/数值/重置）", "Quota ring text details (name / label / figure / reset)",
                [
                    nameof(DeckSettings.QuotaRingNames), nameof(DeckSettings.QuotaRingLabels),
                    nameof(DeckSettings.QuotaRingFigures), nameof(DeckSettings.QuotaRingResets)
                ], kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                descZh: "选择收起配额环旁展示应用名、额度说明、百分比数值或重置时间",
                descEn: "Choose whether to show app name, quota label, figure, or reset time beside collapsed rings",
                kwZh: ["环旁文字", "配额文字", "重置时间", "额度数值"], kwEn: ["ring text", "quota details", "reset time", "figures"],
                isModified: s => s.QuotaRingNames != DefaultSettings.QuotaRingNames || s.QuotaRingLabels != DefaultSettings.QuotaRingLabels
                    || s.QuotaRingFigures != DefaultSettings.QuotaRingFigures || s.QuotaRingResets != DefaultSettings.QuotaRingResets,
                reset: (s, def) =>
                {
                    s.QuotaRingNames = def.QuotaRingNames; s.QuotaRingLabels = def.QuotaRingLabels;
                    s.QuotaRingFigures = def.QuotaRingFigures; s.QuotaRingResets = def.QuotaRingResets;
                }),
            GroupEntry("ai.quotas.apps", PageUsage, "AI 应用与数据源管理（API 密钥/脚本/错峰）", "AI apps, credentials & custom scripts",
                [nameof(DeckSettings.Apps)], kind: SettingControlKind.List, sensitive: true,
                descZh: "管理 Claude、Codex、Cursor、Antigravity 等配额/统计来源、自定义脚本与错峰时段",
                descEn: "Manage AI providers, API credentials, custom scripts, and off-peak periods",
                kwZh: ["Claude", "Codex", "Cursor", "Antigravity", "API Key", "密钥", "脚本", "错峰", "数据源", "Qoder"],
                kwEn: ["claude", "codex", "cursor", "api key", "script", "provider", "off-peak"],
                resetPolicy: ResetPolicy.PageConfirmOnly),

            GroupEntry("ai.prices.catalog", PageModelPrices, "模型价格表与自定义单价", "Model prices catalog",
                [], kind: SettingControlKind.Editor, backing: BackingKind.SystemAction, scope: SettingScope.Global,
                descZh: "查询、更新并覆盖各 LLM 模型的输入/输出/缓存单价", descEn: "Browse, update, and override LLM token pricing",
                kwZh: ["模型价格", "单价", "费用", "Token成本", "计费"], kwEn: ["pricing", "cost", "token price", "llm"],
                resetPolicy: ResetPolicy.UserDataNeverReset),

            GroupEntry("ai.activity.display", PageActivity, "活动统计外观与视图", "Activity visual style, density & tabs",
                [
                    nameof(DeckSettings.ActivityView),
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.VisualStyle)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.Density)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.WeekStart)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.CustomAccent)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.PrivacyRedactExports)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.TabOrder)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.ShowTokensTab)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.ShowGitHubTab)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.ShowLocalGitTab)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.RangePreset)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.CalendarYear)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.CustomStart)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.CustomEnd)}"
                ], kind: SettingControlKind.Composite,
                descZh: "切换热力图/点阵风格、网格密度、强调色、导出脱敏、时间范围与视图标签排序",
                descEn: "Configure heatmap/dot-matrix style, density, accent, export redaction, date range, and tabs",
                kwZh: ["活动统计", "热力图", "贡献图", "GitHub", "Git", "点阵", "脱敏"], kwEn: ["activity", "heatmap", "github", "git", "contributions"],
                isModified: s => s.ActivityView.VisualStyle != DefaultSettings.ActivityView.VisualStyle
                    || s.ActivityView.Density != DefaultSettings.ActivityView.Density
                    || s.ActivityView.WeekStart != DefaultSettings.ActivityView.WeekStart
                    || s.ActivityView.CustomAccent != DefaultSettings.ActivityView.CustomAccent
                    || s.ActivityView.PrivacyRedactExports != DefaultSettings.ActivityView.PrivacyRedactExports
                    || s.ActivityView.ShowTokensTab != DefaultSettings.ActivityView.ShowTokensTab
                    || s.ActivityView.ShowGitHubTab != DefaultSettings.ActivityView.ShowGitHubTab
                    || s.ActivityView.ShowLocalGitTab != DefaultSettings.ActivityView.ShowLocalGitTab
                    || s.ActivityView.RangePreset != DefaultSettings.ActivityView.RangePreset,
                reset: (s, def) => s.ActivityView = def.ActivityView.Copy()),

            GroupEntry("ai.activity.sources", PageActivity, "活动统计数据源（GitHub / 本地 Git / Token）", "Activity data sources",
                [nameof(DeckSettings.ActivitySources)], kind: SettingControlKind.List, sensitive: true,
                descZh: "添加或管理本地 AI 会话、GitHub 账号与本地 Git 仓库统计来源",
                descEn: "Manage local AI logs, GitHub accounts, and local Git repositories",
                kwZh: ["活动数据源", "Git仓库", "GitHub令牌", "导入记录"], kwEn: ["activity sources", "git repo", "github pat"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.ActivitySources.Count > 0),

            GroupEntry("ai.activity.advanced", PageActivity, "活动统计高级设置（色阶、保留期与刷新频率）", "Activity advanced (scale, retention & refresh)",
                [
                    nameof(DeckSettings.ActivityRetentionDays),
                    nameof(DeckSettings.ActivityRefreshSeconds),
                    nameof(DeckSettings.ActivityBackgroundRefresh),
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.ScaleMode)}",
                    $"{nameof(ActivityViewSettings)}.{nameof(ActivityViewSettings.FixedThresholds)}"
                ], kind: SettingControlKind.Composite, level: SettingLevel.Advanced, disclosureGroup: "activity-advanced",
                descZh: "调整热力图色阶模式、固定阈值、历史保留天数与后台刷新周期",
                descEn: "Configure heatmap scale mode, fixed thresholds, retention days, and refresh interval",
                kwZh: ["色阶", "保留天数", "后台刷新", "缓存清理"], kwEn: ["scale mode", "retention", "background refresh"],
                isModified: s => s.ActivityRetentionDays != DefaultSettings.ActivityRetentionDays
                    || s.ActivityRefreshSeconds != DefaultSettings.ActivityRefreshSeconds
                    || s.ActivityBackgroundRefresh != DefaultSettings.ActivityBackgroundRefresh
                    || s.ActivityView.ScaleMode != DefaultSettings.ActivityView.ScaleMode,
                reset: (s, def) =>
                {
                    s.ActivityRetentionDays = def.ActivityRetentionDays;
                    s.ActivityRefreshSeconds = def.ActivityRefreshSeconds;
                    s.ActivityBackgroundRefresh = def.ActivityBackgroundRefresh;
                    s.ActivityView.ScaleMode = def.ActivityView.ScaleMode;
                    s.ActivityView.FixedThresholds = new Dictionary<string, decimal[]>(def.ActivityView.FixedThresholds);
                }),

            // =========================================================================
            // 8. MUSIC (Pages 5, 6, 15)
            // =========================================================================
            Prop("music.style.lyricsEnabled", PageMusicStyle, "显示歌词", "Show lyrics",
                nameof(DeckSettings.LyricsEnabled), s => s.LyricsEnabled, (s, v) => s.LyricsEnabled = v,
                extraBacking: [nameof(DeckSettings.MusicLyricsTranslation)],
                descZh: "在音乐页与收起栏显示实时同步歌词及翻译", descEn: "Show live synced lyrics and translations on the music page and collapsed bar",
                kwZh: ["歌词", "同步歌词", "歌词翻译", "双语歌词"], kwEn: ["lyrics", "translation", "bilingual"],
                isModified: s => s.LyricsEnabled != DefaultSettings.LyricsEnabled || s.MusicLyricsTranslation != DefaultSettings.MusicLyricsTranslation,
                reset: (s, def) => { s.LyricsEnabled = def.LyricsEnabled; s.MusicLyricsTranslation = def.MusicLyricsTranslation; }),
            Prop("music.style.simulatedKaraoke", PageMusicStyle, "模拟逐字歌词", "Simulated word-by-word lyrics",
                nameof(DeckSettings.MusicSimulatedKaraoke), s => s.MusicSimulatedKaraoke, (s, v) => s.MusicSimulatedKaraoke = v,
                level: SettingLevel.Advanced, kwZh: ["逐字歌词", "卡拉OK"], kwEn: ["karaoke", "word-by-word"],
                isReachable: s => s.LyricsEnabled, fallbackAnchorId: "music.style.lyricsEnabled"),
            Prop("music.style.compactText", PageMusicStyle, "收起栏音乐文字", "Collapsed music text",
                nameof(DeckSettings.MusicText), s => s.MusicText, (s, v) => s.MusicText = v,
                kind: SettingControlKind.Choice, kwZh: ["收起歌词", "歌名", "跑马灯"], kwEn: ["compact lyrics", "title", "marquee"]),
            Prop("music.style.trackNotice", PageMusicStyle, "切歌提示", "Track change notice",
                nameof(DeckSettings.MusicTrackNotice), s => s.MusicTrackNotice, (s, v) => s.MusicTrackNotice = v,
                extraBacking: [nameof(DeckSettings.MusicTrackNoticeInPart)],
                kwZh: ["切歌提示", "换歌提醒"], kwEn: ["track notice"],
                isModified: s => s.MusicTrackNotice != DefaultSettings.MusicTrackNotice
                    || s.MusicTrackNoticeInPart != DefaultSettings.MusicTrackNoticeInPart,
                reset: (s, def) =>
                {
                    s.MusicTrackNotice = def.MusicTrackNotice;
                    s.MusicTrackNoticeInPart = def.MusicTrackNoticeInPart;
                }),
            Prop("music.style.compactBehavior", PageMusicStyle, "收起音乐显示细节（封面/暂停隐藏/自适应宽）", "Collapsed music details (cover, paused hide & auto-width)",
                nameof(DeckSettings.MusicPausedHide), s => s.MusicPausedHide, (s, v) => s.MusicPausedHide = v,
                kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                extraBacking: [
                    nameof(DeckSettings.MusicInstrumentalTitle), nameof(DeckSettings.MusicLyricAutoWidth),
                    nameof(DeckSettings.MusicTitleAutoWidth), nameof(DeckSettings.MusicCompactCover),
                    nameof(DeckSettings.MusicIndicatorProgress), nameof(DeckSettings.MusicCompactBackdrop)
                ],
                kwZh: ["暂停隐藏", "封面", "纯音乐", "指示条进度", "收起背景"], kwEn: ["paused hide", "cover", "instrumental", "progress", "backdrop"],
                isModified: s => s.MusicPausedHide != DefaultSettings.MusicPausedHide || s.MusicInstrumentalTitle != DefaultSettings.MusicInstrumentalTitle
                    || s.MusicLyricAutoWidth != DefaultSettings.MusicLyricAutoWidth || s.MusicTitleAutoWidth != DefaultSettings.MusicTitleAutoWidth
                    || s.MusicCompactCover != DefaultSettings.MusicCompactCover || s.MusicIndicatorProgress != DefaultSettings.MusicIndicatorProgress
                    || s.MusicCompactBackdrop != DefaultSettings.MusicCompactBackdrop,
                reset: (s, def) =>
                {
                    s.MusicPausedHide = def.MusicPausedHide; s.MusicInstrumentalTitle = def.MusicInstrumentalTitle;
                    s.MusicLyricAutoWidth = def.MusicLyricAutoWidth; s.MusicTitleAutoWidth = def.MusicTitleAutoWidth;
                    s.MusicCompactCover = def.MusicCompactCover; s.MusicIndicatorProgress = def.MusicIndicatorProgress;
                    s.MusicCompactBackdrop = def.MusicCompactBackdrop;
                }),
            GroupEntry("music.style.expandedLayout", PageMusicStyle, "展开音乐页布局、背景与歌词配色", "Expanded music layout, backdrop & lyric color",
                [
                    nameof(DeckSettings.MusicPageCover), nameof(DeckSettings.MusicLyricsLayout), nameof(DeckSettings.MusicLyricsAlign),
                    nameof(DeckSettings.MusicCaptionOrder), nameof(DeckSettings.MusicBackdrop), nameof(DeckSettings.MusicEqualizerBars),
                    nameof(DeckSettings.EqualizerMode), nameof(DeckSettings.MusicLyricColor), nameof(DeckSettings.MusicLyricCustomColor)
                ], kind: SettingControlKind.Composite,
                descZh: "配置展开音乐页封面、歌词排版与对齐、封面氛围背景、频谱律动与歌词配色",
                descEn: "Configure expanded cover, lyrics layout/alignment, cover backdrop, spectrum mode, and lyric color",
                kwZh: ["音乐样式", "歌词排版", "歌词对齐", "氛围背景", "频谱", "歌词颜色"], kwEn: ["music layout", "backdrop", "spectrum", "lyric color"],
                disabledReason: s => !s.MusicPage ? Loc.T("音乐展开页当前已关闭，请先开启音乐页", "Music page is currently disabled") : null,
                dependencySettingId: "appearance.expanded.pages",
                isModified: s => s.MusicPageCover != DefaultSettings.MusicPageCover || s.MusicLyricsLayout != DefaultSettings.MusicLyricsLayout
                    || s.MusicLyricsAlign != DefaultSettings.MusicLyricsAlign || s.MusicCaptionOrder != DefaultSettings.MusicCaptionOrder
                    || s.MusicBackdrop != DefaultSettings.MusicBackdrop || s.MusicEqualizerBars != DefaultSettings.MusicEqualizerBars
                    || s.EqualizerMode != DefaultSettings.EqualizerMode || s.MusicLyricColor != DefaultSettings.MusicLyricColor,
                reset: (s, def) =>
                {
                    s.MusicPageCover = def.MusicPageCover; s.MusicLyricsLayout = def.MusicLyricsLayout; s.MusicLyricsAlign = def.MusicLyricsAlign;
                    s.MusicCaptionOrder = def.MusicCaptionOrder; s.MusicBackdrop = def.MusicBackdrop; s.MusicEqualizerBars = def.MusicEqualizerBars;
                    s.EqualizerMode = def.EqualizerMode; s.MusicLyricColor = def.MusicLyricColor; s.MusicLyricCustomColor = def.MusicLyricCustomColor;
                }),

            GroupEntry("music.players.ignored", PageMusicPlayers, "忽略的媒体应用", "Ignored media apps",
                [nameof(DeckSettings.IgnoredMediaApps)], kind: SettingControlKind.List, sensitive: true,
                descZh: "屏蔽浏览器或特定视频软件的媒体会话", descEn: "Exclude browsers or specific apps from media tracking",
                kwZh: ["忽略播放器", "屏蔽浏览器", "媒体来源", "SMTC"], kwEn: ["ignored players", "smtc", "exclude media"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.IgnoredMediaApps.Count > 0),

            GroupEntry("music.players.fullControl", PageMusicPlayers, "播放器增强控制（网易云 / Cloudy / 酷狗 / 波点 / Apple Music）", "Enhanced player control (NetEase / Cloudy / KuGou / Bodian / Apple Music)",
                [
                    nameof(DeckSettings.NeteaseAutoFullControl),
                    nameof(DeckSettings.NeteaseFullControl), nameof(DeckSettings.CloudyFullControl),
                    nameof(DeckSettings.KugouFullControl), nameof(DeckSettings.AppleMusicFullControl),
                    nameof(DeckSettings.BodianFullControl)
                ], kind: SettingControlKind.Composite, level: SettingLevel.Expert,
                descZh: "启用网易云音乐、Cloudy、酷狗音乐、波点音乐与 Apple Music 的精确进度、收藏与高级控制",
                descEn: "Enable exact timeline, like, and enhanced controls for NetEase, Cloudy, KuGou, Bodian, and Apple Music",
                kwZh: ["网易云", "Cloudy", "酷狗", "波点", "波点音乐", "QQ音乐", "汽水音乐", "Apple Music", "完整控制", "喜欢", "红心"],
                kwEn: ["netease", "cloudy", "kugou", "bodian", "apple music", "qq music", "full control"],
                resetPolicy: ResetPolicy.PageConfirmOnly,
                isModified: s => s.NeteaseAutoFullControl || s.NeteaseFullControl || s.CloudyFullControl || s.KugouFullControl || s.AppleMusicFullControl || s.BodianFullControl),

            GroupEntry("music.players.lyricTiming", PageMusicPlayers, "歌词时间偏移与其他播放器", "Lyrics timing offset & other players",
                [nameof(DeckSettings.PlayerLyricLeads), nameof(DeckSettings.LyricPlayers)],
                kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                descZh: "按播放器提前或延后歌词时间，并添加未列出的播放器", descEn: "Shift lyrics earlier or later per player and add unlisted players",
                kwZh: ["歌词时间", "歌词提前", "歌词延后", "歌词偏移", "歌词同步", "其他播放器", "添加播放器"],
                kwEn: ["lyrics timing", "lyric offset", "lead", "delay", "other players", "add player"],
                isModified: s => s.PlayerLyricLeads.Count > 0 || s.LyricPlayers.Any(p => Math.Abs(p.Lead) > 0.001),
                reset: (s, _) => { s.PlayerLyricLeads = []; s.LyricPlayers = [.. s.LyricPlayers.Select(p => p with { Lead = 0 })]; }),

            GroupEntry("music.localLyrics.folders", PageLocalLyrics, "本地歌词文件夹", "Local lyric folders",
                [], kind: SettingControlKind.List, backing: BackingKind.SystemAction, scope: SettingScope.System,
                descZh: "添加本地歌词与音频目录，优先读取 .lrc/.krc/.qrc/.ttml 及 MP3/FLAC/M4A 内嵌歌词",
                descEn: "Add local folders to read .lrc/.krc/.qrc/.ttml and embedded MP3/FLAC/M4A lyrics first",
                kwZh: ["本地歌词", "歌词文件夹", "lrc", "krc", "qrc", "ttml", "内嵌歌词", "离线歌词"],
                kwEn: ["local lyrics", "lyric folders", "lrc", "krc", "qrc", "ttml", "embedded lyrics"],
                resetPolicy: ResetPolicy.UserDataNeverReset),

            GroupEntry("music.localLyrics.songs", PageLocalLyrics, "已索引的本地歌词歌曲", "Indexed local lyric songs",
                [], kind: SettingControlKind.List, backing: BackingKind.SystemAction, scope: SettingScope.System,
                descZh: "按歌名、歌手或专辑检索本地歌词文件，选择使用的歌词版本或改用在线歌词",
                descEn: "Search matched songs by title, artist, or album and choose which local lyric file to use",
                kwZh: ["本地歌曲", "歌词列表", "歌词搜索", "在线歌词"],
                kwEn: ["local songs", "lyric list", "online lyrics"],
                resetPolicy: ResetPolicy.UserDataNeverReset),

            GroupEntry("music.gestures.controls", PageMusicGestures, "音乐拖动与触控板手势", "Music drag & touchpad gestures",
                [
                    nameof(DeckSettings.MusicDragLeft), nameof(DeckSettings.MusicDragRight),
                    nameof(DeckSettings.MusicDragUp), nameof(DeckSettings.MusicDragDown),
                    nameof(DeckSettings.MusicSwipeLeft), nameof(DeckSettings.MusicSwipeRight)
                ], kind: SettingControlKind.Composite,
                descZh: "自定义左右上下拖动与双指滑动手势（切歌/暂停/音量）",
                descEn: "Customize drag and touchpad swipe gestures for playback control",
                kwZh: ["手势", "拖动切歌", "触控板", "快捷操作"], kwEn: ["gestures", "swipe", "drag", "touchpad"],
                disabledReason: s => !s.MusicPage ? Loc.T("音乐展开页当前已关闭，请先开启音乐页", "Music page is currently disabled") : null,
                dependencySettingId: "appearance.expanded.pages",
                isModified: s => s.MusicDragLeft != DefaultSettings.MusicDragLeft || s.MusicDragRight != DefaultSettings.MusicDragRight
                    || s.MusicDragUp != DefaultSettings.MusicDragUp || s.MusicDragDown != DefaultSettings.MusicDragDown
                    || s.MusicSwipeLeft != DefaultSettings.MusicSwipeLeft || s.MusicSwipeRight != DefaultSettings.MusicSwipeRight,
                reset: (s, def) =>
                {
                    s.MusicDragLeft = def.MusicDragLeft; s.MusicDragRight = def.MusicDragRight;
                    s.MusicDragUp = def.MusicDragUp; s.MusicDragDown = def.MusicDragDown;
                    s.MusicSwipeLeft = def.MusicSwipeLeft; s.MusicSwipeRight = def.MusicSwipeRight;
                }),

            // =========================================================================
            // 9. SYSTEM MONITOR & SENSORS (Pages 9, 10)
            // =========================================================================
            GroupEntry("monitor.display.palette", PageMonitor, "监控配色与预警色", "Monitor palette & alert colors",
                [nameof(DeckSettings.MonitorPalette), nameof(DeckSettings.MonitorCustomColors), nameof(DeckSettings.CompactWarningColor), nameof(DeckSettings.CompactCriticalColor)],
                kind: SettingControlKind.Color,
                kwZh: ["监控配色", "温度颜色", "负载颜色"], kwEn: ["monitor palette", "colors"],
                isModified: s => s.MonitorPalette != DefaultSettings.MonitorPalette || s.CompactWarningColor is not null || s.CompactCriticalColor is not null,
                reset: (s, def) => { s.MonitorPalette = def.MonitorPalette; s.MonitorCustomColors = def.MonitorCustomColors.Copy(); s.CompactWarningColor = null; s.CompactCriticalColor = null; }),

            Prop("monitor.network.trafficPeriod", PageMonitor, "流量统计周期", "Network traffic period",
                nameof(DeckSettings.MonitorTrafficPeriod), s => s.MonitorTrafficPeriod, (s, v) => s.MonitorTrafficPeriod = v,
                kind: SettingControlKind.Choice, kwZh: ["流量统计", "今日流量", "本月流量", "网速"], kwEn: ["traffic", "bandwidth", "network"]),

            GroupEntry("monitor.gpu.source", PageMonitor, "监控显卡与占用来源", "Monitored GPU & usage source",
                [nameof(DeckSettings.MonitorGpu), nameof(DeckSettings.MonitorGpuName), nameof(DeckSettings.MonitorGpuUsage)],
                kind: SettingControlKind.Choice, level: SettingLevel.Advanced,
                kwZh: ["显卡", "GPU", "核显", "独显", "任务管理器"], kwEn: ["gpu", "graphics", "driver"],
                isModified: s => s.MonitorGpu is not null || s.MonitorGpuUsage != DefaultSettings.MonitorGpuUsage,
                reset: (s, def) => { s.MonitorGpu = null; s.MonitorGpuName = null; s.MonitorGpuUsage = def.MonitorGpuUsage; }),

            GroupEntry("monitor.expanded.layout", PageMonitor, "展开监控读数、核心视图与 4 列网格布局", "Expanded monitor readings, core view & grid layout",
                [
                    nameof(DeckSettings.CoreDisplay), nameof(DeckSettings.CoreMatrixColumns),
                    nameof(DeckSettings.ExpandedGridTiles), nameof(DeckSettings.ExpandedCustomCards), nameof(DeckSettings.ExpandedTable),
                    nameof(DeckSettings.MonitorShowFree), nameof(DeckSettings.MonitorProcesses), nameof(DeckSettings.MonitorSort),
                    nameof(DeckSettings.MonitorMain), nameof(DeckSettings.MonitorTemperatures), nameof(DeckSettings.MonitorStorage),
                    nameof(DeckSettings.MonitorPower), nameof(DeckSettings.MonitorFrames)
                ], kind: SettingControlKind.Editor,
                descZh: "拖拽自定义展开监控页 4 列网格卡片、CPU 核心点阵/柱状、进程排序、硬盘、温度、功耗与帧率",
                descEn: "Customize the 4-column monitor grid, CPU core matrix, processes, storage, temperatures, power, and FPS",
                kwZh: ["系统监控", "CPU", "内存", "硬盘", "温度", "功耗", "帧率", "FPS", "进程", "点阵核心", "网格布局"],
                kwEn: ["cpu", "ram", "disk", "temperature", "power", "fps", "processes", "grid", "matrix"],
                isModified: s => s.CoreDisplay != DefaultSettings.CoreDisplay || s.CoreMatrixColumns != 0
                    || s.ExpandedGridTiles is not null || s.ExpandedCustomCards || s.ExpandedTable is not null
                    || s.MonitorShowFree || !s.MonitorProcesses || s.MonitorSort != DefaultSettings.MonitorSort
                    || s.MonitorMain != DefaultSettings.MonitorMain || s.MonitorTemperatures || !s.MonitorStorage || !s.MonitorPower || s.MonitorFrames,
                reset: (s, def) =>
                {
                    s.CoreDisplay = def.CoreDisplay; s.CoreMatrixColumns = def.CoreMatrixColumns;
                    s.ExpandedGridTiles = null; s.ExpandedCustomCards = false; s.ExpandedTable = null;
                    s.MonitorShowFree = def.MonitorShowFree; s.MonitorProcesses = def.MonitorProcesses; s.MonitorSort = def.MonitorSort;
                    s.MonitorMain = def.MonitorMain; s.MonitorTemperatures = def.MonitorTemperatures; s.MonitorStorage = def.MonitorStorage;
                    s.MonitorPower = def.MonitorPower; s.MonitorFrames = def.MonitorFrames;
                }),

            GroupEntry("monitor.compact.readings", PageMonitor, "收起栏监控指标表", "Compact monitor readings",
                [nameof(DeckSettings.CompactReadings)], kind: SettingControlKind.List,
                descZh: "配置收起时显示的 CPU、内存、GPU、网速与硬盘读数", descEn: "Configure CPU, RAM, GPU, network, and drive readings in collapsed view",
                kwZh: ["收起监控", "网速显示", "硬盘温度", "状态栏读数"], kwEn: ["compact monitor", "readings"],
                isModified: s => !ValuesEqual(s.CompactReadings, DefaultSettings.CompactReadings),
                reset: (s, def) => s.CompactReadings = def.CompactReadings.Select(r => r.Copy()).ToList()),

            GroupEntry("monitor.sensors.enhanced", PageSensors, "增强硬件传感器（PawnIO 驱动与服务）", "Enhanced hardware sensors (PawnIO driver & service)",
                [], kind: SettingControlKind.Action, level: SettingLevel.Expert, backing: BackingKind.SystemAction, scope: SettingScope.System,
                descZh: "安装或管理硬件传感器驱动以读取精确 CPU/主板温度与功耗", descEn: "Install or manage PawnIO driver and sensor service for accurate temperatures & power",
                kwZh: ["传感器", "PawnIO", "硬件温度", "驱动", "功耗"], kwEn: ["sensors", "pawnio", "driver", "hardware temperature"],
                resetPolicy: ResetPolicy.UserDataNeverReset),

            // =========================================================================
            // 10. SHELF: LAYOUT, CLIPBOARD, TRANSFER, SYNC (Pages 17, 13, 14, 18)
            // =========================================================================
            GroupEntry("shelf.layout.arrangement", PageShelfLayout, "中转站分栏与叠放布局", "Shelf columns, arrangement & views",
                [
                    nameof(DeckSettings.ShelfShown), nameof(DeckSettings.ShelfArrangement), nameof(DeckSettings.ShelfSameSideStack),
                    nameof(DeckSettings.ShelfFileShare), nameof(DeckSettings.ShelfClipView), nameof(DeckSettings.ShelfFileView),
                    nameof(DeckSettings.ShelfStripWheelSwitch), nameof(DeckSettings.ShelfMiddleSwitch), nameof(DeckSettings.ShelfSwipeSwitch)
                ], kind: SettingControlKind.Composite,
                descZh: "设置剪贴板与文件中转并排/叠放、栏宽比例、卡片样式与切换手势",
                descEn: "Configure split vs stacked shelf layout, width share, item views, and switching shortcuts",
                kwZh: ["中转站布局", "分栏", "叠放", "宽窄比例", "切换方式"], kwEn: ["shelf layout", "split", "stacked", "sidebar"],
                isModified: s => s.ShelfShown != DefaultSettings.ShelfShown || s.ShelfArrangement != DefaultSettings.ShelfArrangement
                    || s.ShelfSameSideStack != DefaultSettings.ShelfSameSideStack || !Near(s.ShelfFileShare, DefaultSettings.ShelfFileShare)
                    || s.ShelfClipView != DefaultSettings.ShelfClipView || s.ShelfFileView != DefaultSettings.ShelfFileView
                    || s.ShelfStripWheelSwitch != DefaultSettings.ShelfStripWheelSwitch || s.ShelfMiddleSwitch != DefaultSettings.ShelfMiddleSwitch
                    || s.ShelfSwipeSwitch != DefaultSettings.ShelfSwipeSwitch,
                reset: (s, def) =>
                {
                    s.ShelfShown = def.ShelfShown; s.ShelfArrangement = def.ShelfArrangement; s.ShelfSameSideStack = def.ShelfSameSideStack;
                    s.ShelfFileShare = def.ShelfFileShare; s.ShelfClipView = def.ShelfClipView; s.ShelfFileView = def.ShelfFileView;
                    s.ShelfStripWheelSwitch = def.ShelfStripWheelSwitch; s.ShelfMiddleSwitch = def.ShelfMiddleSwitch; s.ShelfSwipeSwitch = def.ShelfSwipeSwitch;
                }),

            Prop("shelf.clipboard.record", PageClipboard, "记录剪贴板历史", "Record clipboard history",
                nameof(DeckSettings.ClipboardRecord), s => s.ClipboardRecord, (s, v) => s.ClipboardRecord = v,
                kwZh: ["剪贴板", "复制历史", "记录"], kwEn: ["clipboard", "history", "record"]),
            Prop("shelf.clipboard.copyNotice", PageClipboard, "复制提示", "Copy toast notice",
                nameof(DeckSettings.ClipboardCopyNotice), s => s.ClipboardCopyNotice, (s, v) => s.ClipboardCopyNotice = v,
                kwZh: ["复制提示", "已复制"], kwEn: ["copy notice", "toast"]),
            Prop("shelf.clipboard.clickCopyOnly", PageClipboard, "点击仅复制不粘贴", "Click to copy only",
                nameof(DeckSettings.ClipboardClickCopyOnly), s => s.ClipboardClickCopyOnly, (s, v) => s.ClipboardClickCopyOnly = v,
                level: SettingLevel.Advanced, kwZh: ["不自动粘贴", "仅复制"], kwEn: ["copy only", "no paste"]),
            GroupEntry("shelf.clipboard.retention", PageClipboard, "剪贴板历史保留时长", "Clipboard history retention",
                [nameof(DeckSettings.ClipboardKeepHistory), nameof(DeckSettings.ClipboardKeepFor)],
                kind: SettingControlKind.Composite, kwZh: ["保留历史", "重启保留", "保存天数"], kwEn: ["keep history", "retention"],
                isModified: s => s.ClipboardKeepHistory != DefaultSettings.ClipboardKeepHistory || s.ClipboardKeepFor != DefaultSettings.ClipboardKeepFor,
                reset: (s, def) => { s.ClipboardKeepHistory = def.ClipboardKeepHistory; s.ClipboardKeepFor = def.ClipboardKeepFor; }),
            GroupEntry("shelf.clipboard.excluded", PageClipboard, "剪贴板排除应用与分类/常用短语", "Excluded apps, categories & quick phrases",
                [nameof(DeckSettings.ClipboardExcluded)], kind: SettingControlKind.List, sensitive: true,
                descZh: "忽略密码管理器等敏感应用，管理剪贴板自动归类与常用短语", descEn: "Exclude password managers and manage clipboard categories & phrases",
                kwZh: ["排除应用", "密码管理器", "隐私", "常用短语", "分类规则"], kwEn: ["exclude", "password manager", "phrases", "categories"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.ClipboardExcluded.Count > 0),

            Prop("shelf.transfer.fileExtensions", PageTransfer, "显示文件扩展名", "Show file extensions",
                nameof(DeckSettings.ShelfFileExtensions), s => s.ShelfFileExtensions, (s, v) => s.ShelfFileExtensions = v,
                descZh: "在文件中转列表中显示文件后缀名", descEn: "Show file name extensions in the file transfer list",
                kwZh: ["扩展名", "后缀名", "文件名", "文件中转"], kwEn: ["file extensions", "suffix", "filename", "file transfer"]),
            Prop("shelf.transfer.dragOut", PageTransfer, "文件拖出方式（复制/移动）", "File drag-out mode (Copy / Move)",
                nameof(DeckSettings.TransferDragOut), s => s.TransferDragOut, (s, v) => s.TransferDragOut = v,
                kind: SettingControlKind.Choice, kwZh: ["文件中转", "拖出", "复制", "移动"], kwEn: ["file transfer", "drag out", "copy", "move"]),
            Prop("shelf.transfer.removeAfterCopyDrop", PageTransfer, "拖出复制后从中转站移除", "Remove file from shelf after copy drop",
                nameof(DeckSettings.TransferRemoveAfterCopyDrop), s => s.TransferRemoveAfterCopyDrop, (s, v) => s.TransferRemoveAfterCopyDrop = v,
                level: SettingLevel.Advanced, kwZh: ["拖出后移除", "自动清理"], kwEn: ["remove after drop"]),

            GroupEntry("shelf.sync.services", PageClipboardSync, "跨设备剪贴板同步（微信输入法 / 豆包 / 局域网）", "Cross-device clipboard sync (WeType / Doubao / LAN)",
                [nameof(DeckSettings.WeTypeClipboardSync), nameof(DeckSettings.DoubaoClipboardSync), nameof(DeckSettings.LanClipboardSync)],
                kind: SettingControlKind.Composite, sensitive: true,
                descZh: "管理本机设备名及手机/电脑间的加密剪贴板同步通道", descEn: "Configure device name and WeType, Doubao, or LAN clipboard sync",
                kwZh: ["剪贴板同步", "跨设备", "微信输入法", "豆包", "局域网互传", "手机同步"], kwEn: ["clipboard sync", "wetype", "doubao", "lan", "phone"],
                resetPolicy: ResetPolicy.UserDataNeverReset,
                isModified: s => s.WeTypeClipboardSync || s.DoubaoClipboardSync || s.LanClipboardSync),

            // =========================================================================
            // 11. NOTICES, APPS/WSL, AGENTS, MAIL (Pages 19, 20, 21, 22)
            // =========================================================================
            GroupEntry("notices.general.styles", PageNoticesGeneral, "通知分级样式与停留时长", "Notification styles & duration",
                [nameof(DeckSettings.NoticeStyles), nameof(DeckSettings.NoticeStaySeconds), nameof(DeckSettings.NoticeSoundVolume)],
                kind: SettingControlKind.Composite,
                descZh: "配置轻提示、闪动、常驻通知的回弹/液态形态、辉光颜色、提示音与音量",
                descEn: "Customize subtle/flash/stay notification rebound/liquid motion, glow color, sound, and volume",
                kwZh: ["通知", "轻提示", "回弹", "形态", "提示音", "铃声", "音量", "辉光", "液态波纹", "停留时间", "静音"], kwEn: ["notice", "notification", "subtle", "rebound", "motion", "sound", "volume", "ringtone", "ripple", "glow", "stay seconds"],
                isModified: s => s.NoticeStaySeconds != DefaultSettings.NoticeStaySeconds
                    || s.NoticeSoundVolume != DefaultSettings.NoticeSoundVolume
                    || !ValuesEqual(s.NoticeStyles, DefaultSettings.NoticeStyles),
                reset: (s, def) => { s.NoticeStyles = def.NoticeStyles.Copy(); s.NoticeStaySeconds = def.NoticeStaySeconds; s.NoticeSoundVolume = def.NoticeSoundVolume; }),
            GroupEntry("notices.general.strip", PageNoticesGeneral, "收起栏通知展示、打开与悬停停留", "Collapsed notice strip, opening & hover stay",
                [
                    nameof(DeckSettings.NoticeStripIcons), nameof(DeckSettings.NoticeStripSummary), nameof(DeckSettings.NoticeLineDot),
                    nameof(DeckSettings.NoticeStripAgents), nameof(DeckSettings.NoticeAgentsMerged), nameof(DeckSettings.NoticeOpensPage),
                    nameof(DeckSettings.NoticeHoverStays)
                ], kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                kwZh: ["未读圆点", "指示条圆点", "通知摘要", "收起通知", "打开通知页", "悬停停留"], kwEn: ["notice strip", "unread", "dot", "summary", "open notices page", "hover stay"],
                isModified: s => s.NoticeStripIcons != DefaultSettings.NoticeStripIcons || s.NoticeStripSummary != DefaultSettings.NoticeStripSummary
                    || s.NoticeLineDot != DefaultSettings.NoticeLineDot
                    || s.NoticeStripAgents != DefaultSettings.NoticeStripAgents || s.NoticeAgentsMerged != DefaultSettings.NoticeAgentsMerged
                    || s.NoticeOpensPage != DefaultSettings.NoticeOpensPage
                    || s.NoticeHoverStays != DefaultSettings.NoticeHoverStays,
                reset: (s, def) =>
                {
                    s.NoticeStripIcons = def.NoticeStripIcons; s.NoticeStripSummary = def.NoticeStripSummary; s.NoticeLineDot = def.NoticeLineDot;
                    s.NoticeStripAgents = def.NoticeStripAgents; s.NoticeAgentsMerged = def.NoticeAgentsMerged; s.NoticeOpensPage = def.NoticeOpensPage;
                    s.NoticeHoverStays = def.NoticeHoverStays;
                }),
            Prop("notices.general.layout", PageNoticesGeneral, "通知页列表位置（左侧 / 右侧）", "Notices page list position (Left / Right)",
                nameof(DeckSettings.NoticeListLeft), s => s.NoticeListLeft, (s, v) => s.NoticeListLeft = v,
                kind: SettingControlKind.Choice,
                descZh: "选择展开通知页的列表显示在左侧还是右侧", descEn: "Place the notices list on the left or right side of the expanded page",
                kwZh: ["通知列表位置", "左侧", "右侧", "通知布局"], kwEn: ["list position", "left", "right", "notices layout"]),
            GroupEntry("notices.general.popup", PageNoticesGeneral, "指示条或隐藏时弹出通知", "Pop up notices on the indicator or when hidden",
                [
                    nameof(DeckSettings.NoticePopupsEnabled), nameof(DeckSettings.NoticePopupsIncludePlain),
                    nameof(DeckSettings.IndicatorNoticeStyle), nameof(DeckSettings.HiddenNoticeStyle)
                ], kind: SettingControlKind.Composite,
                descZh: "配置面板为指示条或隐藏时收到通知的临时弹出样式及是否包含轻提示",
                descEn: "Configure temporary notch/capsule notice popups when collapsed to indicator or hidden",
                kwZh: ["弹出通知", "指示条弹出", "隐藏弹出", "轻提示弹出"], kwEn: ["notice popup", "indicator popup", "hidden popup", "subtle popup"],
                isModified: s => s.NoticePopupsEnabled != DefaultSettings.NoticePopupsEnabled
                    || s.NoticePopupsIncludePlain != DefaultSettings.NoticePopupsIncludePlain
                    || s.IndicatorNoticeStyle != DefaultSettings.IndicatorNoticeStyle
                    || s.HiddenNoticeStyle != DefaultSettings.HiddenNoticeStyle,
                reset: (s, def) =>
                {
                    s.NoticePopupsEnabled = def.NoticePopupsEnabled; s.NoticePopupsIncludePlain = def.NoticePopupsIncludePlain;
                    s.IndicatorNoticeStyle = def.IndicatorNoticeStyle; s.HiddenNoticeStyle = def.HiddenNoticeStyle;
                }),
            Prop("notices.quiet.respectFocus", PageNoticesGeneral, "遵循 Windows 专注时段（免打扰）", "Respect Windows Focus Assist",
                nameof(DeckSettings.NoticeRespectFocus), s => s.NoticeRespectFocus, (s, v) => s.NoticeRespectFocus = v,
                kwZh: ["免打扰", "勿扰", "专注助手", "演示模式", "静默"], kwEn: ["focus assist", "dnd", "do not disturb", "quiet"]),
            GroupEntry("notices.general.history", PageNoticesGeneral, "通知历史记录与重放", "Notification history & replay",
                [nameof(DeckSettings.NoticeHistory), nameof(DeckSettings.NoticeOpenReplay), nameof(DeckSettings.NoticeHistoryHours), nameof(DeckSettings.NoticeListShare)],
                kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                kwZh: ["通知历史", "保存时长", "重放", "分栏比例"], kwEn: ["notice history", "replay", "retention"],
                isModified: s => s.NoticeHistory != DefaultSettings.NoticeHistory || s.NoticeOpenReplay != DefaultSettings.NoticeOpenReplay
                    || s.NoticeHistoryHours != DefaultSettings.NoticeHistoryHours || !Near(s.NoticeListShare, DefaultSettings.NoticeListShare),
                reset: (s, def) =>
                {
                    s.NoticeHistory = def.NoticeHistory; s.NoticeOpenReplay = def.NoticeOpenReplay;
                    s.NoticeHistoryHours = def.NoticeHistoryHours; s.NoticeListShare = def.NoticeListShare;
                }),

            GroupEntry("notices.apps.rules", PageNoticesApps, "应用通知规则（QQ / 微信 / 钉钉 / 飞书）", "Per-app notification rules",
                [nameof(DeckSettings.NoticeApps)], kind: SettingControlKind.List, sensitive: true,
                descZh: "按应用配置重要级别、颜色、提示音与微信/钉钉/飞书内容读取",
                descEn: "Configure per-app priority, colors, sounds, and chat content reading",
                kwZh: ["应用通知", "微信", "QQ", "钉钉", "飞书", "屏蔽通知", "系统横幅"], kwEn: ["app rules", "wechat", "qq", "dingtalk", "feishu", "banners"],
                resetPolicy: ResetPolicy.PageConfirmOnly),
            Prop("notices.apps.cliAccess", PageNoticesApps, "允许命令行与外部程序发送通知", "Allow CLI and external program notices",
                nameof(DeckSettings.NoticeCommandAccess), s => s.NoticeCommandAccess, (s, v) => s.NoticeCommandAccess = v,
                level: SettingLevel.Advanced, kwZh: ["命令行", "brim", "brim-notify", "CLI", "脚本通知"], kwEn: ["cli", "command line", "brim-notify"]),
            GroupEntry("notices.apps.wslDistros", PageNoticesApps, "WSL 通知转发发行版", "WSL distros for notice relay",
                [nameof(DeckSettings.NoticeWslDistros)], kind: SettingControlKind.List, level: SettingLevel.Advanced, sensitive: true,
                descZh: "允许指定的 WSL Linux 发行版将命令行与 Agent 通知转发至 Windows 灵动岛",
                descEn: "Allow selected WSL distros to relay notices and coding-agent events to BrimDeck",
                kwZh: ["WSL", "Ubuntu", "Linux通知", "代理转发"], kwEn: ["wsl", "ubuntu", "relay", "distro"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.NoticeWslDistros.Count > 0),

            GroupEntry("notices.agents.tools", PageAgents, "Coding Agent 工具钩子与审批策略（Windows & WSL）", "Coding agent hooks & approval holds",
                [nameof(DeckSettings.AgentApprovalsHeld), nameof(DeckSettings.AgentQuestionsHeld), nameof(DeckSettings.AgentDesktopOn)],
                kind: SettingControlKind.Composite,
                descZh: "管理 Claude Code、Codex、OpenCode、Cursor 等命令行与桌面客户端的接入、审批等待与 WSL 扫描范围",
                descEn: "Manage coding agent hook installs, desktop clients, approval/question holds, and WSL discovery",
                kwZh: ["Agent", "Claude Code", "Codex", "钩子", "Hooks", "审批提醒", "WSL Agent", "桌面客户端"], kwEn: ["agent", "hooks", "desktop", "approval", "claude code", "codex"],
                isModified: s => s.AgentApprovalsHeld.Count > 0 || s.AgentQuestionsHeld.Count > 0 || s.AgentDesktopOn.Count > 0,
                reset: (s, _) => { s.AgentApprovalsHeld = []; s.AgentQuestionsHeld = []; }),
            GroupEntry("notices.agents.styles", PageAgents, "Agent 各时刻提示样式", "Agent moment notification styles",
                [nameof(DeckSettings.AgentStyles), nameof(DeckSettings.AgentStyleOf)], kind: SettingControlKind.Editor, level: SettingLevel.Advanced,
                descZh: "自定义 Agent 开始、完成、等待审批、提问四种时刻的颜色、波纹与铃声",
                descEn: "Customize light, ripple, and sound for Agent start, done, approval, and question moments",
                kwZh: ["Agent样式", "审批铃声", "完成提醒"], kwEn: ["agent style", "approval sound"],
                resetPolicy: ResetPolicy.PageConfirmOnly, isModified: s => s.AgentStyles.Count > 1 || s.AgentStyleOf.Count > 0),
            GroupEntry("notices.agents.figures", PageAgents, "Agent 会话用量布局与显示项", "Agent session figures layout & items",
                [nameof(DeckSettings.AgentFiguresTable), nameof(DeckSettings.AgentFiguresShown)],
                kind: SettingControlKind.Composite,
                descZh: "配置通知页中 Agent 会话的表格/分格布局及显示的 Token、速度、上下文与耗时等项目",
                descEn: "Configure table or cells layout and which token, speed, context, and duration figures show for agent sessions",
                kwZh: ["会话用量", "输出速度", "Token", "表格", "分格", "Agent速度"], kwEn: ["session figures", "agent speed", "tokens", "table", "cells"],
                isModified: s => s.AgentFiguresTable != DefaultSettings.AgentFiguresTable || !SequenceEquals(s.AgentFiguresShown, DefaultSettings.AgentFiguresShown),
                reset: (s, def) => { s.AgentFiguresTable = def.AgentFiguresTable; s.AgentFiguresShown = [.. def.AgentFiguresShown]; }),
            Prop("notices.agents.localState", PageAgents, "只读监听本地扩展会话状态", "Read-only local extension watcher",
                nameof(DeckSettings.AgentLocalStateWatch), s => s.AgentLocalStateWatch, (s, v) => s.AgentLocalStateWatch = v,
                level: SettingLevel.Advanced,
                descZh: "按需只读观测 Cline、Roo Code、Kilo Code 与 Continue 的本地会话状态（不创建伪审批）",
                descEn: "Opt-in read-only observation of local Cline, Roo Code, Kilo Code, and Continue task state",
                kwZh: ["Cline", "Roo Code", "Kilo Code", "Continue", "只读监听", "扩展状态"], kwEn: ["cline", "roo", "kilo", "continue", "read-only", "local state"]),
            Prop("notices.agents.privacy", PageAgents, "Agent 隐私脱敏模式", "Agent privacy redaction",
                nameof(DeckSettings.AgentPrivacyMode), s => s.AgentPrivacyMode, (s, v) => s.AgentPrivacyMode = v,
                level: SettingLevel.Advanced,
                descZh: "在会话卡片与诊断输出中隐藏敏感命令参数、提示词正文与本机用户名路径",
                descEn: "Redact command arguments, prompt text, credentials, and user paths in agent views",
                kwZh: ["隐私", "脱敏", "隐藏命令", "隐藏提示词", "安全"], kwEn: ["privacy", "redact", "mask", "secrets", "security"]),

            GroupEntry("notices.mail.accounts", PageMail, "已连接邮箱账号（IMAP / Microsoft OAuth）", "Connected mailboxes",
                [nameof(DeckSettings.MailAccounts)], kind: SettingControlKind.List, sensitive: true,
                descZh: "连接 QQ、网易、Outlook、Gmail 或自定义 IMAP 邮箱接收新邮件提醒",
                descEn: "Connect mailboxes via IMAP or Microsoft OAuth for instant mail alerts",
                kwZh: ["邮箱", "邮件", "IMAP", "Outlook", "Gmail", "QQ邮箱"], kwEn: ["mail", "email", "imap", "outlook", "gmail"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.MailAccounts.Count > 0),
            Prop("notices.mail.preferRichText", PageMail, "邮件正文首选显示方式（富文本 / 纯文本）", "Preferred mail body format (Rich / Plain text)",
                nameof(DeckSettings.MailPreferRichText), s => s.MailPreferRichText, (s, v) => s.MailPreferRichText = v,
                kind: SettingControlKind.Choice,
                descZh: "选择邮件正文默认以富文本还是纯文本显示", descEn: "Choose whether email bodies default to rich text or plain text",
                kwZh: ["邮件正文", "富文本", "纯文本", "HTML邮件"], kwEn: ["mail body", "rich text", "plain text", "html mail"]),
            Prop("notices.mail.loadImages", PageMail, "加载邮件图片", "Load email images",
                nameof(DeckSettings.MailLoadImages), s => s.MailLoadImages, (s, v) => s.MailLoadImages = v,
                level: SettingLevel.Advanced,
                descZh: "在富文本邮件中加载内嵌与远程图片（关闭时防发件人追踪）", descEn: "Load inline and remote images in rich text emails",
                kwZh: ["邮件图片", "远程图片", "加载图片", "隐私"], kwEn: ["mail images", "remote images", "inline images"]),
            Prop("notices.codes.copy", PageMail, "自动识别并一键复制验证码", "Recognize verification codes",
                nameof(DeckSettings.NoticeCodeCopy), s => s.NoticeCodeCopy, (s, v) => s.NoticeCodeCopy = v,
                descZh: "对所有应用与邮件通知中的验证码提供一键复制按钮（仅本机识别）",
                descEn: "Detect verification codes in app and mail notices and offer one-click copy locally",
                kwZh: ["验证码", "OTP", "一键复制", "短信验证码"], kwEn: ["verification code", "otp", "2fa", "copy code"]),
            Prop("notices.codes.hide", PageMail, "遮住通知中的验证码", "Mask verification codes",
                nameof(DeckSettings.NoticeCodes), s => s.NoticeCodes, (s, v) => s.NoticeCodes = v,
                level: SettingLevel.Advanced,
                descZh: "用圆点隐藏通知界面上的验证码明文，防止旁人窥屏或录屏泄露",
                descEn: "Mask recognized verification codes behind dots for screen privacy",
                kwZh: ["隐藏验证码", "打码", "防窥屏", "隐私"], kwEn: ["hide code", "mask otp", "privacy"],
                isReachable: s => s.NoticeCodeCopy, fallbackAnchorId: "notices.codes.copy"),

            // =========================================================================
            // 12. WEATHER, AGENDA & DEVICES (Pages 24, 23, 12)
            // =========================================================================
            GroupEntry("weather.location.cities", PageWeather, "天气定位与城市列表", "Weather location & saved cities",
                [nameof(DeckSettings.WeatherCities), $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.UseLocation)}"],
                kind: SettingControlKind.List, sensitive: true,
                descZh: "开启自动定位或添加/切换最多 10 座城市", descEn: "Enable auto-location or manage up to 10 saved cities",
                kwZh: ["城市", "定位", "添加城市", "天气地点"], kwEn: ["city", "location", "gps"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => !s.Weather.UseLocation || s.WeatherCities.Count > 0),
            Prop("weather.display.style", PageWeather, "天气视图样式（经典 / 点阵天空）", "Weather view style (Standard / Dot-matrix sky)",
                $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.Style)}", s => s.Weather.Style, (s, v) => s.Weather.Style = v,
                kind: SettingControlKind.Choice, scope: SettingScope.Global,
                descZh: "切换经典图表天气页或参数化点阵天空天气卡片", descEn: "Choose classic weather layout or parametric dot-matrix sky style",
                kwZh: ["天气样式", "点阵天空", "像素天气", "点阵"], kwEn: ["weather style", "dot matrix", "pixel sky"]),
            Prop("weather.display.backdrop", PageWeather, "点阵天空背景（按位置地形地貌）", "Dot-matrix sky backdrop (location terrain)",
                $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.DotBackdrop)}", s => s.Weather.DotBackdrop, (s, v) => s.Weather.DotBackdrop = v,
                kind: SettingControlKind.Choice, scope: SettingScope.Global,
                descZh: "按位置海拔与周边地貌自动生成定制点阵地平线，或手动指定 15 种风格", descEn: "Automatically adapts the dot-matrix horizon to local topography, or select from 15 styles",
                kwZh: ["点阵背景", "地形", "地貌", "环境背景", "天际线", "高山", "海滨", "沙漠", "火山", "古城", "极地"],
                kwEn: ["dot backdrop", "terrain", "landscape", "skyline", "topography", "environment"]),
            Prop("weather.display.units", PageWeather, "温度与风速单位", "Temperature & wind units",
                $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.Temperature)}", s => s.Weather.Temperature, (s, v) => s.Weather.Temperature = v,
                extraBacking: [$"{nameof(WeatherSettings)}.{nameof(WeatherSettings.Wind)}", $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.Pane)}"],
                kind: SettingControlKind.Choice, scope: SettingScope.Global,
                kwZh: ["摄氏度", "华氏度", "风力等级", "公里每小时", "单位"], kwEn: ["celsius", "fahrenheit", "wind unit"],
                isModified: s => s.Weather.Temperature != DefaultSettings.Weather.Temperature || s.Weather.Wind != DefaultSettings.Weather.Wind,
                reset: (s, def) => { s.Weather.Temperature = def.Weather.Temperature; s.Weather.Wind = def.Weather.Wind; s.Weather.Pane = def.Weather.Pane; }),
            GroupEntry("weather.compact.options", PageWeather, "收起栏天气显示项（城市/天气/体感）", "Collapsed weather display options",
                [
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.CompactCity)}",
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.CompactCondition)}",
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.CompactFeelsLike)}"
                ], kind: SettingControlKind.Composite, scope: SettingScope.Global,
                kwZh: ["收起天气", "体感温度", "城市名"], kwEn: ["compact weather", "feels like"],
                isModified: s => s.Weather.CompactCity || s.Weather.CompactCondition || s.Weather.CompactFeelsLike,
                reset: (s, _) => { s.Weather.CompactCity = false; s.Weather.CompactCondition = false; s.Weather.CompactFeelsLike = false; }),
            GroupEntry("weather.alerts.toggles", PageWeather, "气象预警与降雨提醒", "Weather warnings & rain alerts",
                [
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.Warnings)}",
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.RainAlerts)}"
                ], kind: SettingControlKind.Composite, scope: SettingScope.Global,
                kwZh: ["气象预警", "暴雨预警", "寒潮", "降雨提醒", "下雨提醒"], kwEn: ["weather warnings", "rain alerts", "storm"],
                isModified: s => !s.Weather.Warnings || !s.Weather.RainAlerts,
                reset: (s, _) => { s.Weather.Warnings = true; s.Weather.RainAlerts = true; }),
            GroupEntry("weather.source.provider", PageWeather, "天气数据源（自动 / 和风天气）", "Weather data source (Auto / QWeather)",
                [
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.Source)}",
                    $"{nameof(WeatherSettings)}.{nameof(WeatherSettings.HeFengHost)}"
                ], kind: SettingControlKind.Choice, level: SettingLevel.Advanced, scope: SettingScope.Global, sensitive: true,
                kwZh: ["天气源", "和风天气", "小米天气", "Open-Meteo", "API Host"], kwEn: ["weather source", "qweather", "hefeng", "open-meteo"],
                isModified: s => !string.Equals(s.Weather.Source, DefaultSettings.Weather.Source, StringComparison.OrdinalIgnoreCase),
                reset: (s, def) => s.Weather.Source = def.Weather.Source),

            GroupEntry("agenda.planner.holidays", PageAgenda, "节日显示与国家/地区", "Holidays & countries/regions",
                [nameof(DeckSettings.AgendaHolidays), nameof(DeckSettings.AgendaHolidayRegions)],
                kind: SettingControlKind.Composite,
                descZh: "在月历和计划页中显示所选国家或地区的法定节假日", descEn: "Show public holidays for the chosen countries or regions in the planner",
                kwZh: ["节日", "节假日", "假期", "法定假日", "国家", "地区"], kwEn: ["holidays", "festivals", "countries", "regions"],
                isModified: s => s.AgendaHolidays != DefaultSettings.AgendaHolidays || !SequenceEquals(s.AgendaHolidayRegions, DefaultSettings.AgendaHolidayRegions),
                reset: (s, def) => { s.AgendaHolidays = def.AgendaHolidays; s.AgendaHolidayRegions = [.. def.AgendaHolidayRegions]; }),
            GroupEntry("agenda.planner.options", PageAgenda, "日程与待办规则（历法、周起始、时长、提醒与结转）", "Events & to-dos rules (calendars, week start & reminders)",
                [
                    nameof(DeckSettings.AgendaWeekStart), nameof(DeckSettings.AgendaMainCalendar), nameof(DeckSettings.AgendaSecondCalendar),
                    nameof(DeckSettings.AgendaEventMinutes),
                    nameof(DeckSettings.AgendaRemindTimed), nameof(DeckSettings.AgendaRemindAllDay),
                    nameof(DeckSettings.AgendaSnoozeMinutes), nameof(DeckSettings.AgendaRemindOthers),
                    nameof(DeckSettings.AgendaLeftTodos), nameof(DeckSettings.AgendaDoneTodos),
                    nameof(DeckSettings.AgendaFromNotices)
                ], kind: SettingControlKind.Composite,
                descZh: "配置月历历法（农历/副历）、周起始日、默认日程时长、提前提醒与推迟时间、其他日历提醒、过期/已完成待办处理及从通知建日程",
                descEn: "Configure calendars, week start, default event length, reminders, other calendars, snooze, to-do rollover, and notice capture",
                kwZh: ["日程", "待办", "日历", "历法", "农历", "阴历", "提醒", "推迟", "周一开始", "计划", "其他日历"], kwEn: ["agenda", "calendar", "lunar", "todo", "reminder", "snooze"],
                isModified: s => s.AgendaWeekStart != DefaultSettings.AgendaWeekStart
                    || s.AgendaMainCalendar != DefaultSettings.AgendaMainCalendar || s.AgendaSecondCalendar != DefaultSettings.AgendaSecondCalendar
                    || s.AgendaEventMinutes != DefaultSettings.AgendaEventMinutes
                    || s.AgendaRemindTimed != DefaultSettings.AgendaRemindTimed || s.AgendaRemindAllDay != DefaultSettings.AgendaRemindAllDay
                    || s.AgendaSnoozeMinutes != DefaultSettings.AgendaSnoozeMinutes || s.AgendaRemindOthers != DefaultSettings.AgendaRemindOthers
                    || s.AgendaLeftTodos != DefaultSettings.AgendaLeftTodos
                    || s.AgendaDoneTodos != DefaultSettings.AgendaDoneTodos || s.AgendaFromNotices != DefaultSettings.AgendaFromNotices,
                reset: (s, def) =>
                {
                    s.AgendaWeekStart = def.AgendaWeekStart; s.AgendaMainCalendar = def.AgendaMainCalendar; s.AgendaSecondCalendar = def.AgendaSecondCalendar;
                    s.AgendaEventMinutes = def.AgendaEventMinutes;
                    s.AgendaRemindTimed = def.AgendaRemindTimed; s.AgendaRemindAllDay = def.AgendaRemindAllDay;
                    s.AgendaSnoozeMinutes = def.AgendaSnoozeMinutes; s.AgendaRemindOthers = def.AgendaRemindOthers;
                    s.AgendaLeftTodos = def.AgendaLeftTodos;
                    s.AgendaDoneTodos = def.AgendaDoneTodos; s.AgendaFromNotices = def.AgendaFromNotices;
                }),
            GroupEntry("agenda.strip.display", PageAgenda, "收起栏日程与待办显示", "Collapsed agenda strip",
                [
                    nameof(DeckSettings.AgendaStripMode), nameof(DeckSettings.AgendaStripEvents), nameof(DeckSettings.AgendaStripTodos),
                    nameof(DeckSettings.AgendaStripNote), nameof(DeckSettings.AgendaStripEventForm), nameof(DeckSettings.AgendaStripTodoForm)
                ], kind: SettingControlKind.Composite, level: SettingLevel.Advanced,
                kwZh: ["收起日程", "待办计数", "便签"], kwEn: ["agenda strip", "todo count"],
                isModified: s => s.AgendaStripMode != DefaultSettings.AgendaStripMode || s.AgendaStripEvents != DefaultSettings.AgendaStripEvents
                    || s.AgendaStripTodos != DefaultSettings.AgendaStripTodos || s.AgendaStripNote != DefaultSettings.AgendaStripNote
                    || s.AgendaStripEventForm != DefaultSettings.AgendaStripEventForm || s.AgendaStripTodoForm != DefaultSettings.AgendaStripTodoForm,
                reset: (s, def) =>
                {
                    s.AgendaStripMode = def.AgendaStripMode; s.AgendaStripEvents = def.AgendaStripEvents; s.AgendaStripTodos = def.AgendaStripTodos;
                    s.AgendaStripNote = def.AgendaStripNote; s.AgendaStripEventForm = def.AgendaStripEventForm; s.AgendaStripTodoForm = def.AgendaStripTodoForm;
                }),

            Prop("devices.display.figures", PageDevices, "收起栏显示电量数字", "Show battery percentage in collapsed bar",
                nameof(DeckSettings.DeviceFigures), s => s.DeviceFigures, (s, v) => s.DeviceFigures = v,
                kwZh: ["电量数字", "百分比", "设备电量"], kwEn: ["battery percent", "figures"]),
            GroupEntry("devices.alerts.thresholds", PageDevices, "低电量与警告阈值", "Low & warning battery thresholds",
                [nameof(DeckSettings.DeviceLowPercent), nameof(DeckSettings.DeviceWarningPercent)],
                kind: SettingControlKind.Choice,
                descZh: "自定义低电量与预警百分比（始终保持警告阈值高于低电量阈值）",
                descEn: "Set low and warning battery percentages (warning always stays above low)",
                kwZh: ["低电量", "电量阈值", "充电提醒"], kwEn: ["low battery", "threshold"],
                isModified: s => s.DeviceLowPercent != DefaultSettings.DeviceLowPercent || s.DeviceWarningPercent != DefaultSettings.DeviceWarningPercent,
                reset: (s, def) => { s.DeviceLowPercent = def.DeviceLowPercent; s.DeviceWarningPercent = def.DeviceWarningPercent; }),
            GroupEntry("devices.alerts.notices", PageDevices, "无线设备连接、电量与续航预估提醒", "Device notices & battery estimates",
                [nameof(DeckSettings.DeviceLowNotice), nameof(DeckSettings.DeviceBatteryEstimates), nameof(DeckSettings.DeviceConnectNotice), nameof(DeckSettings.DeviceBatteryNotice)],
                kind: SettingControlKind.Composite,
                kwZh: ["鼠标电量", "键盘电量", "耳机电量", "蓝牙连接提示", "续航预估"], kwEn: ["mouse", "keyboard", "headset", "bluetooth", "battery notice"],
                isModified: s => s.DeviceLowNotice != DefaultSettings.DeviceLowNotice || s.DeviceBatteryEstimates != DefaultSettings.DeviceBatteryEstimates
                    || s.DeviceConnectNotice != DefaultSettings.DeviceConnectNotice || s.DeviceBatteryNotice != DefaultSettings.DeviceBatteryNotice,
                reset: (s, def) =>
                {
                    s.DeviceLowNotice = def.DeviceLowNotice; s.DeviceBatteryEstimates = def.DeviceBatteryEstimates;
                    s.DeviceConnectNotice = def.DeviceConnectNotice; s.DeviceBatteryNotice = def.DeviceBatteryNotice;
                }),
            GroupEntry("devices.list.choices", PageDevices, "无线设备列表与个性配色", "Wireless devices list & colors",
                [nameof(DeckSettings.DeviceChoices)], kind: SettingControlKind.List, sensitive: true,
                descZh: "拖拽排序无线键鼠耳机、自定义名称、显隐与电量色", descEn: "Reorder wireless devices and customize labels, visibility, and colors",
                kwZh: ["无线设备", "蓝牙设备", "接收器", "黑爵", "罗技"], kwEn: ["wireless devices", "bluetooth", "dongle"],
                resetPolicy: ResetPolicy.UserDataNeverReset, isModified: s => s.DeviceChoices.Count > 0),

            // =========================================================================
            // 13. ABOUT & UPDATES (PageAbout = 7)
            // =========================================================================
            GroupEntry("about.updates.channel", PageAbout, "自动检查更新与测试版通道", "Auto-check updates & beta channel",
                [], kind: SettingControlKind.Composite, backing: BackingKind.AppUpdates, scope: SettingScope.System,
                descZh: "检查新版本、自动检查开关、抢先体验测试版与版本更新日志",
                descEn: "Check for updates, toggle auto-check or beta releases, and view release notes",
                kwZh: ["更新", "升级", "测试版", "Beta", "版本日志", "关于"], kwEn: ["update", "upgrade", "beta", "release notes", "version", "about"],
                resetPolicy: ResetPolicy.UserDataNeverReset),
        ]);

        return list;
    }
}
