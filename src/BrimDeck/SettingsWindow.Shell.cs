using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.SettingsCenter;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private sealed record NavItemVisual(string CategoryId, Button Button, Path Icon, TextBlock Label, Ellipse ModifiedDot);

    private SettingsRoute _currentRoute = SettingsRoute.Home;
    private readonly Stack<SettingsRoute> _navHistory = new();
    private readonly Dictionary<string, NavItemVisual> _navItems = new(StringComparer.Ordinal);
    private bool _navigatingHistory;

    // Shell controls rebuilt only on RebuildThemeCore() (theme/language/font change).
    private TextBox? _searchBox;
    private TextBlock? _searchPlaceholder;
    private Button? _searchClearBtn;
    private Button? _backBtn;
    private Button? _chipModified;
    private Button? _chipPinned;
    private Button? _chipAdvanced;
    private TextBlock? _transientBanner;
    private DispatcherTimer? _transientTimer;

    // Search view overlays _scroll so clearing search restores current route in 0 ms without rebuilding.
    private Grid? _bodyHost;
    private DockPanel? _searchHost;
    private ListBox? _searchList;
    private TextBlock? _searchCount;
    private Border? _searchEmptyState;
    private IReadOnlyList<SettingsSearchHit> _currentHits = [];
    private DynamicSearchSnapshot? _dynamicSnapshotCache;
    private bool _pageStaleAfterSearchMutation;

    internal SettingsRoute CurrentRoute => _currentRoute;
    internal bool IsSearchActive => _searchBox is not null && !string.IsNullOrWhiteSpace(_searchBox.Text);

    private void WireShellKeyboard()
    {
        PreviewKeyDown += OnShellPreviewKeyDown;
        KeyDown += OnShellKeyDown;
    }

    private void OnShellPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Never intercept while recording a hotkey or composing in an IME!
        if (_stopHotkeyRecording is not null || e.Key == Key.ImeProcessed) return;

        if (e.Key == Key.Escape && _appDrag is not null)
        {
            EndAppDrag(false);
            e.Handled = true;
            return;
        }

        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) == ModifierKeys.Control && e.Key is Key.F or Key.K)
        {
            FocusSearchBox();
            e.Handled = true;
            return;
        }

        if ((mods & ModifierKeys.Alt) == ModifierKeys.Alt && e.SystemKey == Key.Left)
        {
            NavigateBack();
            e.Handled = true;
            return;
        }

        if (mods == ModifierKeys.None && e.Key == Key.F6)
        {
            ToggleRegionFocus();
            e.Handled = true;
            return;
        }

        // Arrow / Enter navigation inside search results (plus direct brimdeck://settings/... deep links).
        if (_searchBox is not null && _searchBox.IsKeyboardFocused && IsSearchActive)
        {
            if (e.Key == Key.Enter && _searchBox.Text.Trim().StartsWith("brimdeck://settings/", StringComparison.OrdinalIgnoreCase))
            {
                NavigateToSetting(_searchBox.Text.Trim());
                e.Handled = true;
                return;
            }
            if (_searchList is not null && _currentHits.Count > 0)
            {
                if (e.Key == Key.Down)
                {
                    int next = Math.Min(_currentHits.Count - 1, _searchList.SelectedIndex + 1);
                    _searchList.SelectedIndex = next;
                    _searchList.ScrollIntoView(_searchList.SelectedItem);
                    e.Handled = true;
                }
                else if (e.Key == Key.Up)
                {
                    int prev = Math.Max(0, _searchList.SelectedIndex - 1);
                    _searchList.SelectedIndex = prev;
                    _searchList.ScrollIntoView(_searchList.SelectedItem);
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter)
                {
                    int idx = _searchList.SelectedIndex >= 0 ? _searchList.SelectedIndex : 0;
                    if (idx >= 0 && idx < _currentHits.Count)
                    {
                        ActivateSearchHit(_currentHits[idx]);
                        e.Handled = true;
                    }
                }
            }
        }
    }

    private void OnShellKeyDown(object sender, KeyEventArgs e)
    {
        if (_stopHotkeyRecording is not null || e.Key == Key.ImeProcessed) return;
        if (e.Key != Key.Escape || !IsSearchActive) return;

        // Only clear search if no other TextBox or open ComboBox owns Esc.
        if (Keyboard.FocusedElement is TextBox tb && !ReferenceEquals(tb, _searchBox)) return;
        if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return;

        ClearSearch(refocusContent: true);
        e.Handled = true;
    }

    private void ToggleRegionFocus()
    {
        bool inNav = Keyboard.FocusedElement is DependencyObject d && _navigation.IsAncestorOf(d);
        if (inNav)
        {
            if (IsSearchActive && _searchList is not null) _searchList.Focus();
            else FocusFirstControlIn(_content);
        }
        else
        {
            if (_navItems.TryGetValue(_currentRoute.CategoryId, out var item)) item.Button.Focus();
            else FocusFirstControlIn(_navigation);
        }
    }

    internal void FocusSearchBox()
    {
        if (_searchBox is null) return;
        _searchBox.Focus();
        _searchBox.SelectAll();
    }

    internal void ActivateSearchFilter(string filterToken)
    {
        if (_searchBox is null) return;
        string cur = _searchBox.Text.Trim();
        var tokens = cur.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int existing = tokens.FindIndex(t => string.Equals(t, filterToken, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0) tokens.RemoveAt(existing);
        else tokens.Add(filterToken);
        _searchBox.Text = string.Join(' ', tokens);
        _searchBox.CaretIndex = _searchBox.Text.Length;
        _searchBox.Focus();
    }

    internal void ClearSearch(bool refocusContent = false)
    {
        if (_searchBox is not null && _searchBox.Text.Length > 0)
            _searchBox.Text = "";
        UpdateSearchVisibility();
        if (_pageStaleAfterSearchMutation)
        {
            _pageStaleAfterSearchMutation = false;
            ShowRoute(_currentRoute, suppressRestoreFocus: !refocusContent);
            return;
        }
        if (refocusContent) FocusFirstControlIn(_content);
    }

    private void NavigateBack()
    {
        if (_navHistory.Count == 0) return;
        var prev = _navHistory.Pop();
        _navigatingHistory = true;
        try { ShowRoute(prev, suppressRestoreFocus: true); }
        finally { _navigatingHistory = false; }
        UpdateBackButton();
    }

    private void UpdateBackButton()
    {
        if (_backBtn is not null) _backBtn.IsEnabled = _navHistory.Count > 0;
    }

    internal void OnSettingsMutated()
    {
        _dynamicSnapshotCache = null;
        if (!IsLoaded) return;
        var summary = SettingsCatalog.SummarizeModified(S);
        UpdateSidebarModifiedBadges(summary);
        UpdateFilterChipCounts(summary);
        RefreshAnchorIndicators();
        RefreshHomePresetCards();
        if (IsSearchActive) RefreshSearchResults();
    }

    private void RefreshCurrentViewAfterMutation()
    {
        _dynamicSnapshotCache = null;
        if (IsSearchActive)
        {
            _pageStaleAfterSearchMutation = true;
            RefreshSearchResults();
            var summary = SettingsCatalog.SummarizeModified(S);
            UpdateSidebarModifiedBadges(summary);
            UpdateFilterChipCounts(summary);
            return;
        }
        ShowRoute(_currentRoute);
    }

    private void ShowTransientNotice(string text)
    {
        if (_transientBanner is null) return;
        _transientBanner.Text = text;
        _transientBanner.Visibility = Visibility.Visible;
        if (_transientTimer is null)
        {
            _transientTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
            _transientTimer.Tick += (_, _) =>
            {
                _transientTimer.Stop();
                if (_transientBanner is not null) _transientBanner.Visibility = Visibility.Collapsed;
            };
        }
        _transientTimer.Stop();
        _transientTimer.Start();
    }

    // ---- Shell Construction (called inside RebuildThemeCore under using (OwnFonts())) ----
    private Grid BuildSettingsShell()
    {
        var outer = new Grid { Background = UI.Brush(Surface) };
        // 196 DIP sidebar + 20 DIP content side padding = 604 DIP content at 840 DIP MinWidth (fits 600 DIP SettingsMonitor grid).
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        outer.ColumnDefinitions.Add(new ColumnDefinition());

        // Left Sidebar (brand + 11 flat top-level categories: fits in ~442 DIP < 640 DIP MinHeight => 0 scroll).
        var sidebar = new Grid { Background = UI.Brush(Sidebar) };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(76) });
        sidebar.RowDefinitions.Add(new RowDefinition());
        sidebar.Children.Add(Brand(22, new Thickness(20, 0, 20, 0)));

        _navigation.Margin = new Thickness(Space.S8, Space.S4, Space.S4, Space.S12);
        var navigationScroll = new ScrollViewer
        {
            Style = (Style)FindResource("SettingsPageScrollViewer"),
            Content = _navigation,
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(Space.S4, -4, 0, 0),
        };
        Grid.SetRow(navigationScroll, 1);
        sidebar.Children.Add(navigationScroll);
        outer.Children.Add(sidebar);
        outer.Children.Add(new Border { Width = 1, Background = UI.Brush(Divider), HorizontalAlignment = HorizontalAlignment.Right });

        // Build 11 incremental sidebar buttons ONCE per theme/language rebuild.
        BuildSidebar();

        // Top Chrome Bar (52 DIP): Back button + Search Box + Window Caption Buttons (ALL hit-testable in WindowChrome!).
        var topBar = new DockPanel { Height = 46, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 4, Space.Tight, 0) };
        Grid.SetColumn(topBar, 1);

        var windowButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(windowButtons, Dock.Right);
        windowButtons.Children.Add(WindowButton("minimize", Loc.T("最小化", "Minimize"), () => SystemCommands.MinimizeWindow(this)));
        _maximize = WindowButton("maximize", Loc.T("最大化", "Maximize"), () =>
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        windowButtons.Children.Add(_maximize);
        windowButtons.Children.Add(WindowButton("close", Loc.T("关闭设置", "Close settings"), Close, true));
        topBar.Children.Add(windowButtons);

        _backBtn = new Button
        {
            Style = (Style)FindResource("SettingsButton"),
            Content = Stroke("M 8,2 L 3,7 L 8,12", 11, 14, TextSecondary),
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 4, 8, 0),
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = Loc.T("返回上一页 (Alt+←)", "Back (Alt+Left)"),
            IsEnabled = _navHistory.Count > 0,
        };
        AutomationProperties.SetName(_backBtn, Loc.T("返回", "Back"));
        WindowChrome.SetIsHitTestVisibleInChrome(_backBtn, true);
        _backBtn.Click += (_, _) => NavigateBack();
        DockPanel.SetDock(_backBtn, Dock.Left);
        topBar.Children.Add(_backBtn);

        var searchArea = BuildSearchBar();
        searchArea.VerticalAlignment = VerticalAlignment.Top;
        searchArea.Margin = new Thickness(0, 3, 12, 0);
        topBar.Children.Add(searchArea);
        outer.Children.Add(topBar);

        // Main Area below top bar (quick filter strip + status + content/search swap host).
        var main = new DockPanel { Margin = new Thickness(20, 54, 20, Space.S16), MaxWidth = 868 };
        Grid.SetColumn(main, 1);
        outer.Children.Add(main);

        // Filter chip strip + transient feedback banner
        var chipBar = BuildFilterChipBar();
        DockPanel.SetDock(chipBar, Dock.Top);
        main.Children.Add(chipBar);

        _status.Margin = new Thickness(Space.S4, 0, Space.S4, 10);
        _status.FontSize = TextSize.Body;
        DockPanel.SetDock(_status, Dock.Top);
        main.Children.Add(_status);

        _transientBanner = TextLine("", 12, _palette.Positive, FontWeights.Medium);
        _transientBanner.Margin = new Thickness(Space.S4, 0, Space.S4, 8);
        _transientBanner.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_transientBanner, AutomationLiveSetting.Polite);
        DockPanel.SetDock(_transientBanner, Dock.Top);
        main.Children.Add(_transientBanner);

        // Body host swaps between _scroll (current page) and _searchHost (virtualized search results).
        _bodyHost = new Grid();
        _content.Margin = new Thickness(Space.S4);
        _scroll = new ScrollViewer
        {
            Style = (Style)FindResource("SettingsPageScrollViewer"),
            Content = _content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, Space.S4, 0),
            Margin = new Thickness(0, 0, -14, 0),
            Focusable = false,
        };
        _bodyHost.Children.Add(_scroll);

        _searchHost = BuildSearchResultsHost();
        _searchHost.Visibility = Visibility.Collapsed;
        _bodyHost.Children.Add(_searchHost);

        main.Children.Add(_bodyHost);
        return outer;
    }

    private Border BuildSearchBar()
    {
        var grid = new Grid { Height = 32 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var mag = Stroke("M 5.5,1 A 4.5,4.5 0 1 1 5.49,1 M 9,9 L 12.5,12.5", 13, 13, TextTertiary);
        mag.HorizontalAlignment = HorizontalAlignment.Center;
        mag.VerticalAlignment = VerticalAlignment.Center;
        mag.IsHitTestVisible = false;
        grid.Children.Add(mag);

        _searchBox = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = UI.Brush(TextPrimary),
            CaretBrush = UI.Brush(TextPrimary),
            FontFamily = SettingsFont(UiFontRole.Panel),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 0, 4, 0),
        };
        AutomationProperties.SetName(_searchBox, Loc.T("搜索设置", "Search settings"));
        AutomationProperties.SetAutomationId(_searchBox, "settings-search-box");
        WindowChrome.SetIsHitTestVisibleInChrome(_searchBox, true);
        Grid.SetColumn(_searchBox, 1);
        grid.Children.Add(_searchBox);

        _searchPlaceholder = TextLine(
            Loc.T("搜索设置、拼音、@modified… (Ctrl+F)", "Search settings, IDs, @modified… (Ctrl+F)"),
            12, TextTertiary);
        _searchPlaceholder.VerticalAlignment = VerticalAlignment.Center;
        _searchPlaceholder.IsHitTestVisible = false;
        _searchPlaceholder.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(_searchPlaceholder, 1);
        grid.Children.Add(_searchPlaceholder);

        _searchClearBtn = new Button
        {
            Style = (Style)FindResource("SettingsButton"),
            Content = "×",
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 3, 0),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            ToolTip = Loc.T("清除搜索 (Esc)", "Clear search (Esc)"),
        };
        AutomationProperties.SetName(_searchClearBtn, Loc.T("清除搜索", "Clear search"));
        WindowChrome.SetIsHitTestVisibleInChrome(_searchClearBtn, true);
        _searchClearBtn.Click += (_, _) => ClearSearch(refocusContent: true);
        Grid.SetColumn(_searchClearBtn, 2);
        grid.Children.Add(_searchClearBtn);

        var frame = new Border
        {
            Child = grid,
            MaxWidth = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 310,
            Background = UI.Brush(_palette.Input),
            BorderBrush = UI.Brush(_palette.InputBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
        };
        WindowChrome.SetIsHitTestVisibleInChrome(frame, true);
        FieldFocus(frame, _searchBox, () => UI.Brush(_palette.InputBorder));

        _searchBox.TextChanged += (_, _) => OnSearchTextChanged();
        return frame;
    }

    private FrameworkElement BuildFilterChipBar()
    {
        var dock = new DockPanel { Margin = new Thickness(Space.S4, 0, Space.S4, 10) };

        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        _chipModified = MakeFilterChip("@modified", Loc.T("已修改", "Modified"));
        _chipPinned = MakeFilterChip("@pinned", Loc.T("已收藏", "Pinned"));
        _chipAdvanced = MakeFilterChip("@advanced", Loc.T("高级项", "Advanced"));
        chips.Children.Add(_chipModified);
        chips.Children.Add(_chipPinned);
        chips.Children.Add(_chipAdvanced);

        var highlightToggle = new CheckBox
        {
            Style = (Style)FindResource("SettingsToggle"),
            Content = TextLine(Loc.T("高亮修改", "Highlight modified"), 11.5, TextSecondary),
            IsChecked = _app.SettingsCenterState.HighlightModified,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        AutomationProperties.SetName(highlightToggle, Loc.T("高亮显示已修改设置", "Highlight modified settings"));
        highlightToggle.Checked += (_, _) => { _app.SettingsCenterState.HighlightModified = true; _app.SaveSettingsCenterState(); RefreshAnchorIndicators(); };
        highlightToggle.Unchecked += (_, _) => { _app.SettingsCenterState.HighlightModified = false; _app.SaveSettingsCenterState(); RefreshAnchorIndicators(); };
        DockPanel.SetDock(highlightToggle, Dock.Right);
        dock.Children.Add(highlightToggle);
        dock.Children.Add(chips);

        UpdateFilterChipCounts();
        return dock;
    }

    private Button MakeFilterChip(string token, string label)
    {
        var btn = new Button
        {
            Style = (Style)FindResource("SettingsOutlineButton"),
            Content = label,
            FontSize = 11.5,
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 0, 6, 0),
            Tag = token,
        };
        AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => ActivateSearchFilter(token);
        return btn;
    }

    private void UpdateFilterChipCounts(SettingsCatalog.ModifiedSummary? summary = null)
    {
        int mod = summary?.Total ?? SettingsCatalog.CountModified(S);
        int pin = _app.SettingsCenterState.PinnedIds.Count;
        if (_chipModified is not null)
            _chipModified.Content = mod > 0 ? Loc.T($"已修改 ({mod})", $"Modified ({mod})") : Loc.T("已修改", "Modified");
        if (_chipPinned is not null)
            _chipPinned.Content = pin > 0 ? Loc.T($"已收藏 ({pin})", $"Pinned ({pin})") : Loc.T("已收藏", "Pinned");
    }

    private DockPanel BuildSearchResultsHost()
    {
        var host = new DockPanel();
        var topRow = new DockPanel { Margin = new Thickness(Space.S4, 0, Space.S4, 10) };
        _searchCount = TextLine("", 12, TextSecondary);
        _searchCount.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(_searchCount, AutomationLiveSetting.Polite);
        var clearLink = ActionButton(Loc.T("返回页面 (Esc)", "Back to page (Esc)"), () => ClearSearch(refocusContent: true));
        clearLink.FontSize = 11.5;
        clearLink.Padding = new Thickness(8, 3, 8, 3);
        DockPanel.SetDock(clearLink, Dock.Right);
        topRow.Children.Add(clearLink);
        topRow.Children.Add(_searchCount);
        DockPanel.SetDock(topRow, Dock.Top);
        host.Children.Add(topRow);

        _searchEmptyState = new Border
        {
            Visibility = Visibility.Collapsed,
            Background = UI.Brush(_palette.Inset),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20, 18, 20, 18),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(Space.S4, 4, Space.S4, 0),
        };
        var emptyStack = new StackPanel();
        emptyStack.Children.Add(TextLine(Loc.T("没有找到匹配的设置", "No matching settings"), TextSize.Strong, TextPrimary, FontWeights.SemiBold));
        var hint = TextLine(Loc.T(
            "试试关键词、拼音首字母（如 tmd / kjzq / qxyj），或使用过滤语法：@modified、@pinned、@recent、@level:expert、@cat:weather。",
            "Try keywords, Setting IDs, or structured filters such as @modified, @pinned, @recent, @level:expert, @cat:life."),
            12, TextSecondary);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 6, 0, 0);
        emptyStack.Children.Add(hint);
        _searchEmptyState.Child = emptyStack;

        _searchList = new ListBox
        {
            Style = (Style)FindResource("SettingsSearchList"),
            Margin = new Thickness(0, 0, -14, 0),
            Padding = new Thickness(Space.S4, 0, Space.S4, Space.S12),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(_searchList, Loc.T("搜索结果", "Search results"));
        _searchList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _searchList.SelectedIndex is >= 0 and int i && i < _currentHits.Count)
            {
                ActivateSearchHit(_currentHits[i]);
                e.Handled = true;
            }
        };

        var stackArea = new Grid();
        stackArea.Children.Add(_searchList);
        stackArea.Children.Add(_searchEmptyState);
        host.Children.Add(stackArea);
        return host;
    }

    private void OnSearchTextChanged()
    {
        UpdateSearchVisibility();
        if (IsSearchActive) RefreshSearchResults();
    }

    private void UpdateSearchVisibility()
    {
        bool active = IsSearchActive;
        if (_searchPlaceholder is not null) _searchPlaceholder.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        if (_searchClearBtn is not null) _searchClearBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (_scroll is not null) _scroll.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        if (_searchHost is not null) _searchHost.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshSearchResults()
    {
        if (_searchBox is null || _searchList is null || _searchCount is null || _searchEmptyState is null) return;
        using (OwnFonts())
        {
            _dynamicSnapshotCache ??= DynamicSearchSnapshot.FromSettings(S, PanelTheme.UserThemes.Select(t => t.DisplayName).ToList());
            var hits = SettingsSearchEngine.Search(_searchBox.Text, S, _app.SettingsCenterState, _dynamicSnapshotCache);
            _currentHits = hits;

            _searchCount.Text = Loc.T($"找到 {hits.Count} 项匹配设置", $"{hits.Count} matching settings");
            _searchList.Items.Clear();

            if (hits.Count == 0)
            {
                _searchEmptyState.Visibility = Visibility.Visible;
                _searchList.Visibility = Visibility.Collapsed;
                return;
            }

            _searchEmptyState.Visibility = Visibility.Collapsed;
            _searchList.Visibility = Visibility.Visible;

            foreach (var hit in hits)
            {
                var item = new ListBoxItem
                {
                    Content = BuildSearchHitItem(hit),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 0, 6),
                };
                _searchList.Items.Add(item);
            }

            _searchList.SelectedIndex = 0;
        }
    }

    private FrameworkElement BuildSearchHitItem(SettingsSearchHit hit)
    {
        var h = hit;
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };

        // Right quick actions: Reset (if modified & inline resettable) + Pin + Jump chevron
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(actions, Dock.Right);

        if (h.Descriptor is { CanInlineReset: true } desc && h.IsModified)
        {
            var resetBtn = ActionButton(Loc.T("重置", "Reset"), () => ApplySingleSettingReset(desc));
            resetBtn.FontSize = 11;
            resetBtn.Padding = new Thickness(7, 2, 7, 2);
            resetBtn.Margin = new Thickness(0, 0, 4, 0);
            actions.Children.Add(resetBtn);
        }

        if (h.Descriptor is not null)
        {
            var pinBtn = ActionButton(h.IsPinned ? "★" : "☆", () =>
            {
                var result = _app.SettingsCenterState.TryTogglePin(h.Id);
                if (result == TogglePinResult.Full)
                {
                    ShowTransientNotice(Loc.T($"收藏已达上限（{SettingsCenterState.MaxPinned} 项），请先取消一项后再收藏", $"Pinned limit ({SettingsCenterState.MaxPinned}) reached. Unpin an item first."));
                    return;
                }
                if (result == TogglePinResult.Invalid) return;
                _app.SaveSettingsCenterState();
                RefreshSearchResults();
                UpdateFilterChipCounts();
            });
            pinBtn.FontSize = 11.5;
            pinBtn.Padding = new Thickness(6, 2, 6, 2);
            pinBtn.Margin = new Thickness(0, 0, 4, 0);
            pinBtn.ToolTip = h.IsPinned ? Loc.T("取消收藏", "Unpin") : Loc.T("收藏", "Pin");
            actions.Children.Add(pinBtn);
        }
        row.Children.Add(actions);

        var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleLine = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        titleLine.Children.Add(TextLine(h.Title, TextSize.Body, TextPrimary, FontWeights.SemiBold));

        if (h.IsModified)
        {
            var modTag = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 0, 5, 0),
                Margin = new Thickness(6, 0, 0, 0),
                Child = TextLine(Loc.T("已修改", "Modified"), 10.5, _palette.Accent, FontWeights.Medium)
            };
            modTag.SetResourceReference(Border.BackgroundProperty, "SettingsAccentTint");
            titleLine.Children.Add(modTag);
        }
        if (h.Level != SettingLevel.Basic)
        {
            string lvl = h.Level == SettingLevel.Expert ? Loc.T("专家", "Expert") : Loc.T("高级", "Advanced");
            var lvlTag = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 0, 5, 0),
                Margin = new Thickness(6, 0, 0, 0),
                Background = UI.Brush(_palette.Inset),
                Child = TextLine(lvl, 10.5, TextTertiary)
            };
            titleLine.Children.Add(lvlTag);
        }
        textCol.Children.Add(titleLine);

        string metaText = string.IsNullOrEmpty(h.MatchHint)
            ? h.Breadcrumb
            : $"{h.Breadcrumb}  ·  {h.MatchHint}";
        var metaLine = TextLine(metaText, 11.5, TextTertiary);
        metaLine.Margin = new Thickness(0, 2, 0, 0);
        textCol.Children.Add(metaLine);

        if (!string.IsNullOrWhiteSpace(h.Description))
        {
            var descLine = TextLine(h.Description, 11.5, TextSecondary);
            descLine.TextTrimming = TextTrimming.CharacterEllipsis;
            descLine.Margin = new Thickness(0, 2, 0, 0);
            textCol.Children.Add(descLine);
        }
        row.Children.Add(textCol);

        var card = new Border
        {
            Child = row,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = UI.Brush(_palette.Inset),
            BorderBrush = UI.Brush(_palette.RowDivider),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 10, 8),
            Cursor = Cursors.Hand,
        };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject src && IsInsideButton(src)) return;
            ActivateSearchHit(h);
            e.Handled = true;
        };
        return card;
    }

    private static bool IsInsideButton(DependencyObject node)
    {
        for (DependencyObject? cur = node; cur is not null; cur = VisualTreeHelper.GetParent(cur))
            if (cur is Button) return true;
        return false;
    }

    private void ActivateSearchHit(SettingsSearchHit hit)
    {
        if (hit.Descriptor is not null)
            NavigateToSetting(hit.Descriptor.Id);
        else
            NavigateToSetting(hit.AnchorId ?? hit.Id, hit.DisclosureGroupId, hit.Route);
    }

    // ---- Incremental 11-Item Sidebar ----
    private void BuildSidebar()
    {
        _navigation.Children.Clear();
        _navItems.Clear();

        foreach (var cat in SettingsCatalog.Categories)
        {
            var c = cat;
            var dock = new DockPanel();

            var dot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = UI.Brush(_palette.Accent),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 2, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            DockPanel.SetDock(dot, Dock.Right);
            dock.Children.Add(dot);

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var icon = CategoryIcon(c.IconKey, TextSecondary);
            icon.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(icon);

            var label = TextLine(c.Title, TextSize.Body, TextSecondary);
            label.ClearValue(TextBlock.ForegroundProperty);
            row.Children.Add(label);

            if (c.Id == "about")
            {
                _updateBadge = UpdateBadge();
                row.Children.Add(_updateBadge);
            }

            dock.Children.Add(row);

            var btn = new Button
            {
                Style = (Style)FindResource("SettingsNav"),
                Content = dock,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 3),
                Padding = new Thickness(11, 7, 10, 7),
            };
            icon.SetBinding(Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { Source = btn });
            AutomationProperties.SetName(btn, c.Title);
            AutomationProperties.SetAutomationId(btn, "nav:" + c.Id);
            btn.Click += (_, _) =>
            {
                ClearSearch(refocusContent: false);
                var target = c.Sections[0];
                ShowRoute(new SettingsRoute(c.Id, target.Id, target.LegacyPage));
            };

            _navigation.Children.Add(btn);
            _navItems[c.Id] = new NavItemVisual(c.Id, btn, icon, label, dot);
        }

        UpdateSidebarSelection();
        UpdateSidebarModifiedBadges();
    }

    private void UpdateSidebarSelection()
    {
        foreach (var (catId, item) in _navItems)
        {
            bool selected = catId == _currentRoute.CategoryId;
            item.Button.Tag = selected ? "Selected" : null;
            item.Label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void UpdateSidebarModifiedBadges(SettingsCatalog.ModifiedSummary? summary = null)
    {
        var mod = summary ?? SettingsCatalog.SummarizeModified(S);
        foreach (var (catId, item) in _navItems)
        {
            if (catId is "home" or "modules" or "about") { item.ModifiedDot.Visibility = Visibility.Collapsed; continue; }
            item.ModifiedDot.Visibility = mod.ForCategory(catId) > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static Path CategoryIcon(string iconKey, string color) => Stroke(iconKey switch
    {
        "home" => "M 2,7.5 L 8,2 L 14,7.5 M 3.5,6.5 V 13.5 H 12.5 V 6.5",
        "modules" => "M 1.5,1.5 H 6.5 V 6.5 H 1.5 Z M 9.5,1.5 H 14.5 V 6.5 H 9.5 Z M 1.5,9.5 H 6.5 V 14.5 H 1.5 Z M 9.5,9.5 H 14.5 V 14.5 H 9.5 Z",
        "general" => "M 1,4 H 15 M 1,12 H 15 M 5,1 V 7 M 11,9 V 15",
        "appearance" => "M 8,1 C 4,1 1,4 1,8 C 1,12 4,15 8,15 C 9.4,15 9.6,13.6 8.8,12.8 C 8,12 8.6,10.5 10,10.5 H 12 C 13.7,10.5 15,9.2 15,7.5 C 15,4 12,1 8,1 Z M 4.6,8 V 8.1 M 6,4.8 V 4.9 M 9.6,4.4 V 4.5",
        "ai" => "M 8,1.5 L 9.8,6.2 L 14.5,8 L 9.8,9.8 L 8,14.5 L 6.2,9.8 L 1.5,8 L 6.2,6.2 Z",
        "music" => "M 6,12.5 V 3 L 14,1.5 V 11 M 6,12.5 A 2,2 0 1 1 2,12.5 A 2,2 0 1 1 6,12.5 M 14,11 A 2,2 0 1 1 10,11 A 2,2 0 1 1 14,11",
        "monitor" => "M 1,9 H 4 L 6,4 L 9,13 L 11,7 L 12,9 H 15",
        "shelf" => "M 1.5,9 L 3.5,3 H 12.5 L 14.5,9 V 13 A 1,1 0 0 1 13.5,14 H 2.5 A 1,1 0 0 1 1.5,13 Z M 1.5,9 H 5.5 L 6.5,10.5 H 9.5 L 10.5,9 H 14.5",
        "notices" => "M 2.3,12.3 H 13.7 M 3.5,12.3 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.3 M 6.4,13 A 1.6,1.6 0 0 0 9.6,13",
        "life" => "M 11.7,12.7 H 6 A 4.7,4.7 0 1 1 10.5,6.7 H 11.7 A 3,3 0 1 1 11.7,12.7 Z",
        _ => "M 8,1 A 7,7 0 1 1 7.99,1 M 8,7 V 12 M 8,4 V 4.2"
    }, 15, 15, color);

    // ---- Clean Unified Lifecycle Disposal ----
    private void CleanupCurrentPage(SettingsRoute nextRoute)
    {
        ClearPageAnchors();
        _stopHotkeyRecording?.Invoke();
        _soundTry?.Stop();
        _syncNameTimer?.Stop();
        _activityTestCts?.Cancel();
        _activityTestCts?.Dispose();
        _activityTestCts = null;
        _sourceTestCancellation?.Cancel();
        if (nextRoute.LegacyPage != ThemePage) WatchThemeFolder(false);
        LeaveLocalLyrics();
        EndAppDrag(false, false);
        _appRowMotionVersions.Clear();
        _sourceRows.Clear();
        _appRows = null;
        _priceTable = null;
        _aboutUpdateView = null;
        _refreshSensors = null;
        _categories = _favorites = null;
        _exceptionsReservedHeight = 0;
        _exceptionsOpen = false;
        _exceptionsHost = null;
        _ignoredOpen = false;
        _ignoredHost = null;
        if (_scroll is not null) _scroll.ScrollChanged -= ExceptionsScrollChanged;
    }

    // ---- Unified Route Switcher (keeps _page 100% synced for all 15+ partial files) ----
    public void ShowRoute(SettingsRoute route, bool suppressRestoreFocus = false)
    {
        using (OwnFonts()) ShowRouteCore(route, suppressRestoreFocus);
    }

    private void ShowRouteCore(SettingsRoute route, bool suppressRestoreFocus)
    {
        if (IsSearchActive)
        {
            _pageStaleAfterSearchMutation = false;
            ClearSearch(refocusContent: false);
        }
        bool sameRoute = route == _currentRoute && _content.Children.Count > 0;
        if (!suppressRestoreFocus) RememberFocus(); else _focusToRestore = null;

        if (!sameRoute && !_navigatingHistory && _content.Children.Count > 0)
        {
            _navHistory.Push(_currentRoute);
            UpdateBackButton();
        }

        if (!sameRoute)
        {
            _expandedSource = null;
            _openSizes.Clear();
            _openSeeThrough.Clear();
            _phraseEdit = null;
            _agendaResult = null;
            if (_preview) { _preview = false; _app.PreviewDeck.Preview(false); }
        }

        double keep = sameRoute ? Math.Max(_scroll.VerticalOffset, _keptOffset) : (route == _currentRoute ? _keptOffset : 0);
        _keptOffset = 0;

        CleanupCurrentPage(route);

        _currentRoute = route;
        _page = route.LegacyPage ?? -1;
        _content.Children.Clear();
        _scroll.ScrollToTop();

        var summary = SettingsCatalog.SummarizeModified(S);
        UpdateSidebarSelection();
        UpdateSidebarModifiedBadges(summary);
        UpdateFilterChipCounts(summary);

        // Build unified Header: Breadcrumb + Title + Restore Page Defaults + Sub-Tab Strip (<= 4 tabs).
        BuildPageHeader(route, summary);

        if (route == SettingsRoute.Home)
        {
            HomePage();
        }
        else if (route == SettingsRoute.Modules)
        {
            ModulesHubPage();
        }
        else if (route.LegacyPage is int legacyPage)
        {
            RenderLegacyPage(legacyPage);
        }

        if (_content.Children.Count > 0 && _content.Children[^1] is Border lastGroup)
            lastGroup.Margin = new Thickness(lastGroup.Margin.Left, lastGroup.Margin.Top, lastGroup.Margin.Right, 0);

        if (keep > 0) { _scroll.UpdateLayout(); _scroll.ScrollToVerticalOffset(keep); _scroll.UpdateLayout(); }
        if (!suppressRestoreFocus) RestoreFocus();
    }

    private void BuildPageHeader(SettingsRoute route, SettingsCatalog.ModifiedSummary summary)
    {
        var cat = SettingsCatalog.FindCategory(route.CategoryId);
        var sec = SettingsCatalog.FindSection(route.CategoryId, route.SectionId);

        var headerWrap = new StackPanel { Margin = new Thickness(0, 0, 0, route.LegacyPage == 7 ? 10 : 16) };

        // Breadcrumb when inside a multi-section category
        if (cat is not null && cat.Sections.Count > 1 && sec is not null)
        {
            var crumb = TextLine($"{cat.Title}  ›  {sec.Title}", 11.5, TextTertiary);
            crumb.Margin = new Thickness(0, 0, 0, 4);
            headerWrap.Children.Add(crumb);
        }

        var head = new DockPanel();
        if (sec?.SupportsPageReset == true && route.LegacyPage is int pageIdx)
        {
            var reset = ActionButton(Loc.T("恢复本页默认", "Restore defaults"), () =>
            {
                if (Confirm(Loc.T("恢复默认", "Restore defaults"), ResetConfirmText(pageIdx), Loc.T("恢复默认", "Restore defaults")))
                    ResetPage();
            });
            reset.FontSize = TextSize.Caption;
            DockPanel.SetDock(reset, Dock.Right);
            head.Children.Add(reset);
        }

        string titleText = route == SettingsRoute.Home
            ? Loc.T("常用设置", "Home")
            : route == SettingsRoute.Modules
                ? Loc.T("功能管理", "Modules")
                : sec?.Title ?? cat?.Title ?? "";
        head.Children.Add(route.LegacyPage == 7 ? Wordmark(26) : TextLine(titleText, 22, TextPrimary, FontWeights.SemiBold));
        headerWrap.Children.Add(head);

        // Sub-tab strip for categories with 2..4 sections (WrapPanel fits cleanly at 840 DIP).
        if (cat is not null && cat.Sections.Count > 1)
        {
            var tabs = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var s in cat.Sections)
            {
                var target = s;
                bool active = target.Id == route.SectionId;
                int secMod = summary.ForSection(cat.Id, target.Id);
                string tabLabel = secMod > 0 ? $"{target.Title} · {secMod}" : target.Title;

                var tabBtn = new Button
                {
                    Style = (Style)FindResource("SettingsButton"),
                    Content = TextLine(tabLabel, 12, active ? _palette.Accent : TextSecondary, active ? FontWeights.SemiBold : FontWeights.Normal),
                    Padding = new Thickness(11, 5, 11, 5),
                    Margin = new Thickness(0, 0, 6, 4),
                };
                if (active)
                {
                    tabBtn.SetResourceReference(Button.BackgroundProperty, "SettingsAccentTint");
                    tabBtn.SetResourceReference(Button.BorderBrushProperty, "SettingsAccent");
                    tabBtn.BorderThickness = new Thickness(1);
                }
                AutomationProperties.SetName(tabBtn, target.Title);
                AutomationProperties.SetAutomationId(tabBtn, $"tab:{cat.Id}/{target.Id}");
                tabBtn.Click += (_, _) => ShowRoute(new SettingsRoute(cat.Id, target.Id, target.LegacyPage));
                tabs.Children.Add(tabBtn);
            }
            headerWrap.Children.Add(tabs);
        }

        _content.Children.Add(headerWrap);
    }

    private void RenderLegacyPage(int page)
    {
        switch (page)
        {
            case 0: General(); break;
            case 1: Compact(); break;
            case 2: Expanded(); break;
            case 3: Pages(); break;
            case 4: ModelPrices(); break;
            case 5: MusicStyle(); break;
            case 6: Players(); break;
            case 7: About(); break;
            case ThemePage: ThemesPage(); break;
            case MonitorSettingsPage: MonitorSettings(); break;
            case SensorsPage: SensorsSettings(); break;
            case HotkeysPage: HotkeysSettings(); break;
            case DevicesSettingsPage: DevicesSettings(); break;
            case ClipboardSettingsPage: ClipboardSettings(); break;
            case TransferSettingsPage: TransferSettings(); break;
            case ClipboardSyncSettingsPage: ClipboardSyncSettings(); break;
            case ShelfLayoutSettingsPage: ShelfLayoutSettings(); break;
            case MusicGesturesPage: MusicGesturesSettings(); break;
            case ProfilesPage: ProfilesSettings(); break;
            case NoticesSettingsPage: NoticesPage(); break;
            case NoticeAppsSettingsPage: NoticeAppsPage(); break;
            case AgentsSettingsPage: AgentsSettings(); break;
            case MailSettingsPage: MailSettings(); break;
            case AgendaSettingsPage: AgendaSettings(); break;
            case WeatherSettingsPage: WeatherSettings(); break;
            case LocalLyricsPage: LocalLyricsSettings(); break;
            case ActivitySettingsPage: ActivitySettings(); break;
        }
    }
}
