using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.SettingsCenter;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private readonly Dictionary<string, Border> _pageAnchors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action> _disclosureOpeners = new(StringComparer.Ordinal);
    private readonly HashSet<string> _openDisclosures = new(StringComparer.Ordinal);
    private int _navGeneration;
    private Border? _conditionBanner;

    // Window-level singleton micro-toolbar attached on hover/focus to any anchored setting row.
    private Border? _microToolbar;
    private Button? _microPinButton;
    private Button? _microResetButton;
    private Button? _microCopyButton;
    private string? _microSettingId;
    private Border? _microHost;

    private void ClearPageAnchors()
    {
        DetachMicroToolbar();
        _pageAnchors.Clear();
        _disclosureOpeners.Clear();
        _conditionBanner = null;
    }

    private void EnsureMicroToolbar()
    {
        if (_microToolbar is not null) return;

        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        _microPinButton = MakeMicroButton("☆", Loc.T("收藏此设置", "Pin setting"), () =>
        {
            if (_microSettingId is null) return;
            var result = _app.SettingsCenterState.TryTogglePin(_microSettingId);
            if (result == TogglePinResult.Full)
            {
                ShowTransientNotice(Loc.T($"收藏已达上限（{SettingsCenterState.MaxPinned} 项），请先取消一项后再收藏", $"Pinned limit ({SettingsCenterState.MaxPinned}) reached. Unpin an item first."));
                return;
            }
            if (result == TogglePinResult.Invalid) return;
            _app.SaveSettingsCenterState();
            UpdateMicroToolbarState(_microSettingId);
            UpdateFilterChipCounts();
            ShowTransientNotice(result == TogglePinResult.Pinned ? Loc.T("已添加到首页收藏", "Pinned to Home") : Loc.T("已取消收藏", "Unpinned"));
        });
        _microResetButton = MakeMicroButton("↺", Loc.T("恢复此项默认值", "Reset this setting to default"), () =>
        {
            if (_microSettingId is null || !SettingsCatalog.TryGet(_microSettingId, out var desc) || !desc.CanInlineReset) return;
            ApplySingleSettingReset(desc);
        });
        _microCopyButton = MakeMicroButton("⎘", Loc.T("复制设置深链接", "Copy settings deep link"), () =>
        {
            if (_microSettingId is null || !SettingsCatalog.TryGet(_microSettingId, out var desc)) return;
            try
            {
                Clipboard.SetText(desc.DeepLink);
                ShowTransientNotice(Loc.T($"已复制链接：{desc.DeepLink}", $"Copied link: {desc.DeepLink}"));
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException) { }
        });

        bar.Children.Add(_microPinButton);
        bar.Children.Add(_microResetButton);
        bar.Children.Add(_microCopyButton);

        _microToolbar = new Border
        {
            Child = bar,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -10, 4, 0),
            Visibility = Visibility.Collapsed,
        };
        _microToolbar.SetResourceReference(Border.BackgroundProperty, "SettingsPopup");
        _microToolbar.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        Panel.SetZIndex(_microToolbar, 20);
    }

    private Button MakeMicroButton(string glyph, string tip, Action click)
    {
        var btn = new Button
        {
            Content = glyph,
            Style = (Style)FindResource("SettingsButton"),
            Width = 22,
            Height = 20,
            Padding = new Thickness(0),
            FontSize = 11,
            Margin = new Thickness(1, 0, 1, 0),
            ToolTip = tip,
        };
        AutomationProperties.SetName(btn, tip);
        btn.Click += (_, _) => click();
        return btn;
    }

    private void DetachMicroToolbar()
    {
        if (_microToolbar?.Parent is Panel p) p.Children.Remove(_microToolbar);
        if (_microToolbar is not null) _microToolbar.Visibility = Visibility.Collapsed;
        _microHost = null;
        _microSettingId = null;
    }

    private void AttachMicroToolbar(string settingId, Border anchorHost, Grid overlay)
    {
        EnsureMicroToolbar();
        if (_microToolbar is null) return;
        if (_microHost == anchorHost && _microSettingId == settingId && _microToolbar.Visibility == Visibility.Visible)
            return;

        if (_microToolbar.Parent is Panel prev) prev.Children.Remove(_microToolbar);
        overlay.Children.Add(_microToolbar);
        _microHost = anchorHost;
        _microSettingId = settingId;
        UpdateMicroToolbarState(settingId);
        _microToolbar.Visibility = Visibility.Visible;
    }

    private void UpdateMicroToolbarState(string settingId)
    {
        if (_microPinButton is null || _microResetButton is null) return;
        bool pinned = _app.SettingsCenterState.IsPinned(settingId);
        _microPinButton.Content = pinned ? "★" : "☆";
        _microPinButton.ToolTip = pinned ? Loc.T("取消收藏", "Unpin setting") : Loc.T("收藏此设置", "Pin setting");
        AutomationProperties.SetName(_microPinButton, (string)_microPinButton.ToolTip);

        bool canReset = SettingsCatalog.TryGet(settingId, out var desc) &&
                        desc.CanInlineReset && desc.IsModified?.Invoke(S) == true;
        _microResetButton.Visibility = canReset ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplySingleSettingReset(SettingDescriptor desc)
    {
        if (!desc.CanInlineReset || desc.Reset is null) return;
        if (desc.ApplyEffect == ApplyEffect.StartupRegistration)
        {
            if (Native.StartupRegistration.Mode() == StartupMode.HighPriority)
            {
                SaveStatus(Loc.T("高优先级自启动需在“开机自启动”选项中手动切换（需要管理员确认）。",
                    "High-priority startup must be changed directly on the Start with Windows row (requires administrator approval)."), true);
                return;
            }
            try { Native.StartupRegistration.SetEnabled(false); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                SaveStatus(Loc.T("无法恢复自启动设置：", "Could not restore startup setting: ") + ex.Message, true);
                return;
            }
        }

        Change(s => desc.Reset(s, SettingsCatalog.Defaults));
        ShowTransientNotice(Loc.T($"已恢复“{desc.Title}”为默认值", $"Reset \"{desc.Title}\" to default"));
        if (desc.ApplyEffect == ApplyEffect.RebuildWindow)
            RebuildTheme();
        else
            RefreshCurrentViewAfterMutation();
    }

    /// <summary>
    /// Wraps a setting row with a stable catalog Setting ID anchor:
    /// - Sets stable UIA AutomationId ("setting:&lt;id&gt;")
    /// - Draws 3px Accent left bar when modified (plus tint wash when HighlightModified is active)
    /// - Shows "Restart required" pill and inline DisabledReason banner when applicable
    /// - Attaches the window-level singleton micro-toolbar on hover/focus
    /// </summary>
    private FrameworkElement Anchor(string settingId, FrameworkElement row)
    {
        SettingsCatalog.TryGet(settingId, out var desc);
        bool modified = desc?.IsModified?.Invoke(S) == true;
        bool highlight = _app.SettingsCenterState.HighlightModified && modified;

        var overlay = new Grid();
        var stack = new StackPanel();
        stack.Children.Add(row);

        // Optional metadata chips (Restart required / Disabled prerequisite hint)
        string? disabledReason = desc?.DisabledReason?.Invoke(S);
        if (desc?.RequiresRestart == true || !string.IsNullOrEmpty(disabledReason))
        {
            var meta = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (desc?.RequiresRestart == true)
            {
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    Background = UI.Brush(_palette.Inset),
                    BorderBrush = UI.Brush(_palette.Caution),
                    BorderThickness = new Thickness(1),
                    Child = TextLine(Loc.T("需重启生效", "Restart required"), 11, _palette.Caution, FontWeights.Medium)
                };
                meta.Children.Add(pill);
            }
            if (!string.IsNullOrEmpty(disabledReason))
            {
                var note = TextLine(disabledReason, 11.5, TextTertiary);
                note.VerticalAlignment = VerticalAlignment.Center;
                note.Margin = new Thickness(0, 0, 6, 0);
                meta.Children.Add(note);
                if (!string.IsNullOrEmpty(desc?.DependencySettingId) &&
                    SettingsCatalog.TryGet(desc.DependencySettingId, out var dep))
                {
                    var jump = ActionButton(Loc.T($"前往“{dep.Title}” ›", $"Go to \"{dep.Title}\" ›"), () => NavigateToSetting(dep.Id));
                    jump.FontSize = 11;
                    jump.Padding = new Thickness(6, 1, 6, 1);
                    meta.Children.Add(jump);
                }
            }
            stack.Children.Add(meta);
        }

        overlay.Children.Add(stack);

        var leftBar = new Border
        {
            Width = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(1.5),
            Margin = new Thickness(-8, 6, 0, 6),
            Visibility = modified ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        leftBar.SetResourceReference(Border.BackgroundProperty, "SettingsAccent");
        overlay.Children.Add(leftBar);

        var wrapper = new Border
        {
            Child = overlay,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(-4, 0, -4, 0),
            Tag = settingId,
        };
        if (highlight)
            wrapper.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTint");

        AutomationProperties.SetAutomationId(wrapper, "setting:" + settingId);
        _pageAnchors[settingId] = wrapper;

        wrapper.MouseEnter += (_, _) => AttachMicroToolbar(settingId, wrapper, overlay);
        wrapper.MouseLeave += (_, _) =>
        {
            if (_microHost == wrapper && !wrapper.IsKeyboardFocusWithin)
                DetachMicroToolbar();
        };
        wrapper.GotKeyboardFocus += (_, _) => AttachMicroToolbar(settingId, wrapper, overlay);
        wrapper.LostKeyboardFocus += (_, _) =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_microHost == wrapper && !wrapper.IsKeyboardFocusWithin && !wrapper.IsMouseOver)
                    DetachMicroToolbar();
            });
        };

        return wrapper;
    }

    /// <summary>
    /// Creates a standard Group(...) wrapped with a stable Setting ID anchor for composite/group settings.
    /// </summary>
    private void AnchorGroup(string settingId, params FrameworkElement[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            if (panel.Children.Count > 0) panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            panel.Children.Add(row);
        }
        var inner = new Border { Child = panel, Background = Brushes.Transparent, BorderBrush = UI.Brush(Divider), BorderThickness = new Thickness(0, 1, 0, 0) };
        var anchored = Anchor(settingId, inner);
        if (anchored is FrameworkElement fe) fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top, fe.Margin.Right, 28);
        Target.Children.Add(anchored);
    }

    /// <summary>
    /// Registers an existing section element (e.g. a custom editor or card grid already built) under a Setting ID
    /// so Search & Deep Links can scroll, highlight, and focus it without changing its visual layout.
    /// </summary>
    private void RegisterElementAnchor(string settingId, FrameworkElement element)
    {
        if (element is Border b)
        {
            AutomationProperties.SetAutomationId(b, "setting:" + settingId);
            _pageAnchors[settingId] = b;
            return;
        }
        if (element.Parent is Panel parent)
        {
            int idx = parent.Children.IndexOf(element);
            if (idx >= 0)
            {
                parent.Children.RemoveAt(idx);
                var wrapped = Anchor(settingId, element);
                parent.Children.Insert(idx, wrapped);
            }
        }
    }

    private void RefreshAnchorIndicators()
    {
        bool highlightOn = _app.SettingsCenterState.HighlightModified;
        foreach (var (id, wrapper) in _pageAnchors)
        {
            if (!SettingsCatalog.TryGet(id, out var desc)) continue;
            bool mod = desc.IsModified?.Invoke(S) == true;
            if (highlightOn && mod)
                wrapper.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTint");
            else
                wrapper.Background = Brushes.Transparent;

            if (wrapper.Child is Grid overlay)
            {
                foreach (var child in overlay.Children)
                {
                    if (child is Border b && Math.Abs(b.Width - 3) < 0.1)
                        b.Visibility = mod ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        }
        if (_microSettingId is not null) UpdateMicroToolbarState(_microSettingId);
    }

    /// <summary>
    /// Progressive Disclosure collapsible section for Advanced/Expert setting groups.
    /// Automatically expands when navigated to via Search or Deep Link.
    /// </summary>
    private FrameworkElement DisclosureSection(
        string groupId,
        string title,
        SettingLevel level,
        Func<IEnumerable<FrameworkElement>> buildRows,
        string? summary = null,
        string[]? trackedSettingIds = null)
    {
        bool isOpen = _openDisclosures.Contains(groupId);
        int modifiedCount = 0;
        if (trackedSettingIds is not null)
        {
            foreach (string id in trackedSettingIds)
                if (SettingsCatalog.TryGet(id, out var d) && d.IsModified?.Invoke(S) == true) modifiedCount++;
        }

        var bodyHost = new StackPanel { Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, Space.S8, 0, 0) };
        bool built = false;
        void EnsureBuilt()
        {
            if (built) return;
            built = true;
            using (OwnFonts())
            {
                var rows = buildRows().ToArray();
                if (rows.Length > 0) bodyHost.Children.Add(MakeGroupCard(rows));
            }
        }
        if (isOpen) EnsureBuilt();

        var chevron = Stroke("M 3,5 L 7,9 L 11,5", 14, 14, TextSecondary);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = new RotateTransform(isOpen ? 0 : -90);
        chevron.Margin = new Thickness(0, 0, 8, 0);

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(chevron);
        titleRow.Children.Add(TextLine(title, TextSize.Body, TextPrimary, FontWeights.SemiBold));

        string levelText = level == SettingLevel.Expert ? Loc.T("专家", "Expert") : Loc.T("高级", "Advanced");
        var levelPill = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(8, 0, 0, 0),
            Background = UI.Brush(_palette.Inset),
            Child = TextLine(levelText, 11, TextTertiary, FontWeights.Medium)
        };
        titleRow.Children.Add(levelPill);

        if (modifiedCount > 0)
        {
            var modPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(6, 0, 0, 0),
                Child = TextLine(Loc.T($"{modifiedCount} 项已修改", $"{modifiedCount} modified"), 11, _palette.Accent, FontWeights.Medium)
            };
            modPill.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTint");
            titleRow.Children.Add(modPill);
        }

        var headerStack = new StackPanel();
        headerStack.Children.Add(titleRow);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            var sub = TextLine(summary, 11.5, TextSecondary);
            sub.Margin = new Thickness(22, 2, 0, 0);
            sub.TextWrapping = TextWrapping.Wrap;
            headerStack.Children.Add(sub);
        }

        var toggleBtn = new Button
        {
            Style = (Style)FindResource("SettingsButton"),
            Content = headerStack,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 4, 0, 0),
        };
        AutomationProperties.SetName(toggleBtn, title);
        AutomationProperties.SetAutomationId(toggleBtn, "disclosure:" + groupId);

        void SetOpen(bool open)
        {
            if (open) { _openDisclosures.Add(groupId); EnsureBuilt(); }
            else _openDisclosures.Remove(groupId);
            bodyHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.RenderTransform = new RotateTransform(open ? 0 : -90);
        }

        toggleBtn.Click += (_, _) => SetOpen(bodyHost.Visibility != Visibility.Visible);
        _disclosureOpeners[groupId] = () => SetOpen(true);

        var wrap = new StackPanel { Margin = new Thickness(0, 0, 0, Space.S16) };
        wrap.Children.Add(toggleBtn);
        wrap.Children.Add(bodyHost);
        return wrap;
    }

    private Border MakeGroupCard(FrameworkElement[] rows)
    {
        var panel = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
                panel.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(0, 2, 0, 2) });
            panel.Children.Add(rows[i]);
        }
        return new Border
        {
            Child = panel,
            Background = UI.Brush(Inset),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 4, 16, 4),
        };
    }

    /// <summary>
    /// Pre-opens any collapsible disclosure group (both new DisclosureSection and legacy page-local toggles)
    /// before ShowRoute builds the destination page.
    /// </summary>
    private void PrepareDisclosure(string? disclosureGroupId)
    {
        if (string.IsNullOrEmpty(disclosureGroupId)) return;
        _openDisclosures.Add(disclosureGroupId);

        switch (disclosureGroupId)
        {
            case "theme-advanced":
                _themeAdvancedOpen = true;
                break;
            case "fullscreen-rules":
                _exceptionsOpen = true;
                break;
            case "music-ignored":
                _ignoredOpen = true;
                break;
            case "activity-advanced":
                _activityAdvancedOpen = true;
                break;
            case "expanded-sizes":
                foreach (DeckPage p in Enum.GetValues<DeckPage>()) _openSizes.Add(p);
                break;
        }
    }

    /// <summary>
    /// Navigates cleanly to any SettingDescriptor ID, deep link, or search hit:
    /// clears search, expands collapsed/advanced disclosures, respects ConditionGate (non-mutating),
    /// scrolls into view with 48 DIP breathing room, pulses accent highlight, and moves keyboard focus.
    /// </summary>
    internal void NavigateToSetting(string settingId, string? explicitDisclosureGroup = null, SettingsRoute? explicitRoute = null)
    {
        int gen = ++_navGeneration;

        if (settingId.StartsWith("brimdeck://", StringComparison.OrdinalIgnoreCase))
        {
            var (parsedRoute, parsedId) = SettingsCatalog.ParseDeepLink(settingId);
            if (parsedId is not null) settingId = parsedId;
            else if (parsedRoute is { } r) { ClearSearch(refocusContent: true); ShowRoute(r, suppressRestoreFocus: true); return; }
            else return;
        }

        SettingsCatalog.TryGet(settingId, out var desc);
        SettingsRoute targetRoute = explicitRoute ?? desc?.Route ?? SettingsRoute.Home;
        string? disclosure = explicitDisclosureGroup ?? desc?.DisclosureGroupId;

        if (desc is not null)
        {
            _app.SettingsCenterState.RecordVisit(desc.Id);
            _app.SaveSettingsCenterState();
        }

        // Check ConditionGate transitively: NEVER mutate user settings silently; instead walk to the first actionable prerequisite.
        string anchorTargetId = desc?.Id ?? settingId;
        string? gatedMessage = null;
        if (desc?.IsReachable is not null && !desc.IsReachable(S))
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { desc.Id };
            SettingDescriptor cur = desc;
            SettingDescriptor? reachableDep = null;
            for (int hop = 0; hop < 6; hop++)
            {
                string? fallback = cur.FallbackAnchorId ?? cur.DependencySettingId;
                if (string.IsNullOrEmpty(fallback) || !visited.Add(fallback) || !SettingsCatalog.TryGet(fallback, out var next))
                    break;
                reachableDep = next;
                if (next.IsReachable is null || next.IsReachable(S))
                    break;
                cur = next;
            }
            if (reachableDep is not null)
            {
                anchorTargetId = reachableDep.Id;
                targetRoute = reachableDep.Route;
                disclosure = reachableDep.DisclosureGroupId;
                gatedMessage = Loc.T(
                    $"“{desc.Title}”当前不可用，请先检查前置设置“{reachableDep.Title}”。",
                    $"\"{desc.Title}\" is currently hidden or disabled. Check prerequisite \"{reachableDep.Title}\" first.");
            }
        }

        ClearSearch(refocusContent: false);
        PrepareDisclosure(disclosure);
        ShowRoute(targetRoute, suppressRestoreFocus: true);

        if (gatedMessage is not null)
            ShowConditionBanner(gatedMessage);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (gen != _navGeneration || !IsLoaded) return;

            if (!string.IsNullOrEmpty(disclosure) && _disclosureOpeners.TryGetValue(disclosure, out var opener))
                opener();

            if (!_pageAnchors.TryGetValue(anchorTargetId, out var target))
                return;

            target.UpdateLayout();
            target.BringIntoView(new Rect(-8, -48, Math.Max(40, target.ActualWidth) + 16, Math.Max(44, target.ActualHeight) + 96));
            PulseHighlight(target);
            FocusFirstControlIn(target);
        });
    }

    private void ShowConditionBanner(string message)
    {
        if (_conditionBanner is not null && _content.Children.Contains(_conditionBanner))
            _content.Children.Remove(_conditionBanner);

        var text = TextLine(message, TextSize.Body, _palette.Caution, FontWeights.Medium);
        text.TextWrapping = TextWrapping.Wrap;
        _conditionBanner = new Border
        {
            Child = text,
            Background = UI.Brush(_palette.Inset),
            BorderBrush = UI.Brush(_palette.Caution),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, Space.S12),
        };
        int insertAt = _content.Children.Count > 0 ? 1 : 0;
        _content.Children.Insert(insertAt, _conditionBanner);
    }

    private void PulseHighlight(Border target)
    {
        var accentColor = (Color)ColorConverter.ConvertFromString(_palette.Accent);
        var brush = new SolidColorBrush(accentColor);
        target.BorderBrush = brush;

        if (!Soft.Enabled)
        {
            var clearTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            clearTimer.Tick += (_, _) =>
            {
                clearTimer.Stop();
                if (ReferenceEquals(target.BorderBrush, brush)) target.BorderBrush = Brushes.Transparent;
            };
            clearTimer.Start();
            return;
        }

        var anim = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1450) };
        anim.KeyFrames.Add(new LinearColorKeyFrame(accentColor, KeyTime.FromPercent(0.0)));
        anim.KeyFrames.Add(new LinearColorKeyFrame(accentColor, KeyTime.FromPercent(0.55)));
        anim.KeyFrames.Add(new LinearColorKeyFrame(Color.FromArgb(0, accentColor.R, accentColor.G, accentColor.B), KeyTime.FromPercent(1.0)));
        anim.Completed += (_, _) =>
        {
            if (ReferenceEquals(target.BorderBrush, brush)) target.BorderBrush = Brushes.Transparent;
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    internal bool HasAnchor(string settingId) => _pageAnchors.ContainsKey(settingId);
    internal int AnchorCount => _pageAnchors.Count;
    internal int SidebarCategoryCount => _navItems.Count;
    internal double SidebarScrollableHeight => _navigation.Parent is ScrollViewer sv ? sv.ScrollableHeight : 0;
    internal void SetSearchQueryForTest(string query)
    {
        if (_searchBox is null) return;
        _searchBox.Text = query;
    }
    internal int VisibleSearchHitCount => _currentHits.Count;
    internal bool ConditionBannerVisible => _conditionBanner is not null && _content.Children.Contains(_conditionBanner);

    private static void FocusFirstControlIn(DependencyObject root)
    {
        var target = FindFirstFocusable(root);
        target?.Focus();
    }

    private static FrameworkElement? FindFirstFocusable(DependencyObject node)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement fe && fe.IsVisible && fe.IsEnabled && fe.Focusable &&
                fe is Control and not ScrollViewer)
                return fe;
            var nested = FindFirstFocusable(child);
            if (nested is not null) return nested;
        }
        return null;
    }
}
