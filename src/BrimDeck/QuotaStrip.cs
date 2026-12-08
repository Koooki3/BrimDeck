using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

internal readonly record struct QuotaDetailEntry(string Label, string Figure, string Reset)
{
    public bool Any => Label.Length > 0 || Figure.Length > 0 || Reset.Length > 0;
}

internal readonly record struct QuotaStripItem(IReadOnlyList<double?> Shares, string Color, string Tip, string Letter, bool Stale, string Name, IReadOnlyList<QuotaDetailEntry> Details)
{
    public bool HasDetail => Name.Length > 0 || Details.Any(d => d.Any);
}

// Quota rings paired with optional detail labels (application name and one or more metric label/figure/reset entries) in the collapsed row.
internal sealed class QuotaStrip : Canvas
{
    private readonly double _scale, _ringGap, _textGap, _ringSize, _dpi;
    private readonly PanelLook _look;
    private readonly IReadOnlyList<QuotaStripItem> _items;
    private double _lineGap = -1;

    public IReadOnlyList<QuotaStripItem> Items => _items;
    public IReadOnlyList<double> ItemWidths { get; }
    public double PreferredWidth { get; private set; }
    public double RowHeight { get; }

    private static FrameworkElement? BuildDetailPanel(QuotaStripItem item, double scale, double dpi, double rowHeight, PanelLook look, out double textWidth)
    {
        textWidth = 0;
        if (!item.HasDetail) return null;
        double safeScale = BrimDeck.Core.CompactMusicLayout.SafeScale(scale);
        double font = Math.Max(1, BrimDeck.Core.CompactMusicLayout.Half(11.5 * safeScale));
        double partGap = Math.Round(4 * safeScale);
        double safeDpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
        // Every part is as tall as the row, so CompactWords stands its words on the row's midline (CompactLine.Middle).
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Height = rowHeight };
        void AddPart(string text, string color, FontWeight weight, double extraGap = 0)
        {
            if (text.Length == 0) return;
            var part = new CompactWords(text, font, color, weight) { Height = rowHeight };
            if (panel.Children.Count > 0) part.Margin = new Thickness(partGap + extraGap, 0, 0, 0);
            panel.Children.Add(part);
        }
        AddPart(item.Name, look.Primary, FontWeights.SemiBold);
        bool firstEntry = true;
        foreach (var detail in item.Details)
        {
            if (!detail.Any) continue;
            if (!firstEntry) AddPart("·", look.Tertiary, FontWeights.Normal, Math.Round(1 * safeScale));
            AddPart(detail.Label, look.Secondary, FontWeights.Normal, firstEntry ? 0 : Math.Round(1 * safeScale));
            AddPart(detail.Figure, look.Primary, FontWeights.SemiBold);
            AddPart(detail.Reset, look.Tertiary, FontWeights.Normal);
            firstEntry = false;
        }
        panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        textWidth = DevicePixels.Up(panel.DesiredSize.Width, safeDpi);
        if (item.Stale)
        {
            // Keep stale dimming on an inner layer so ReadingsCarousel's reset fade does not overwrite it.
            panel.Opacity = BrimDeck.Core.UsageLastSeen.Dimmed;
            var wrapper = new Border { Child = panel, Height = rowHeight };
            wrapper.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return wrapper;
        }
        return panel;
    }

    // Builds one quota item with its ring pinned on the left while only the overflowing detail text scrolls beside it.
    public static FrameworkElement CreatePinnedRow(QuotaStripItem item, CompactMusicLayout layout, double dpi, double window, double edge, TimeSpan elapsed, bool animate, double cut, PanelLook? look, out ReadingsCarousel? carousel)
    {
        carousel = null;
        double safeScale = layout.Scale;
        double ringSize = layout.RingSize;
        double textGap = Math.Round(5 * safeScale);
        double rowHeight = layout.RowHeight;
        var theme = look ?? PanelTheme.Main;
        var panel = BuildDetailPanel(item, safeScale, dpi, rowHeight, theme, out double textWidth);
        double detailWindow = Math.Max(0, window - ringSize - textGap);
        var host = new Canvas
        {
            Width = window,
            Height = rowHeight,
            ToolTip = item.Tip,
            ClipToBounds = true
        };
        var ring = QuotaCarousel.Ring((item.Shares, item.Color, item.Tip, item.Letter, item.Stale), ringSize, layout.RingThickness, safeScale, theme);
        SetLeft(ring, 0);
        SetTop(ring, (rowHeight - ringSize) / 2);
        host.Children.Add(ring);
        if (panel is not null && detailWindow > .5)
        {
            if (textWidth > detailWindow + .5 || cut > 0)
            {
                double travel = cut > 0 ? 0 : Math.Max(0, textWidth - detailWindow);
                carousel = new ReadingsCarousel(panel, textWidth, detailWindow, travel, Math.Min(edge, textGap), elapsed, animate, cut);
                SetLeft(carousel, ringSize + textGap);
                SetTop(carousel, (rowHeight - carousel.Height) / 2);
                host.Children.Add(carousel);
            }
            else
            {
                SetLeft(panel, ringSize + textGap);
                SetTop(panel, (rowHeight - panel.Height) / 2);
                host.Children.Add(panel);
            }
        }
        AutomationProperties.SetName(host, Loc.T("配额环 ", "Quota rings ") + item.Tip);
        return host;
    }

    public QuotaStrip(IReadOnlyList<QuotaStripItem> items, CompactMusicLayout layout, double ringGap, double dpi, PanelLook? look = null)
    {
        _items = items;
        _scale = layout.Scale;
        _ringGap = ringGap;
        _textGap = Math.Round(5 * _scale);
        _ringSize = layout.RingSize;
        _dpi = double.IsFinite(dpi) && dpi > 0 ? dpi : 1;
        _look = look ?? PanelTheme.Main;
        RowHeight = layout.RowHeight;

        double SnapUp(double v) => DevicePixels.Up(v, _dpi);
        var widths = new double[items.Count];
        var labels = new FrameworkElement?[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            double w = _ringSize;
            if (BuildDetailPanel(items[i], _scale, _dpi, RowHeight, _look, out double textW) is { } panel)
            {
                labels[i] = panel;
                w += _textGap + textW;
            }
            widths[i] = SnapUp(w);
        }
        ItemWidths = widths;
        PreferredWidth = items.Count == 0 ? 0 : widths.Sum() + Math.Max(0, items.Count - 1) * _ringGap;
        Width = PreferredWidth;
        Height = RowHeight;

        double x = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var ring = QuotaCarousel.Ring((items[i].Shares, items[i].Color, items[i].Tip, items[i].Letter, items[i].Stale), _ringSize, layout.RingThickness, layout.RingScale, _look);
            SetLeft(ring, x);
            SetTop(ring, (RowHeight - _ringSize) / 2);
            Children.Add(ring);
            if (labels[i] is { } label)
            {
                SetLeft(label, x + _ringSize + _textGap);
                SetTop(label, (RowHeight - label.DesiredSize.Height) / 2);
                Children.Add(label);
            }
            x += widths[i] + _ringGap;
        }
        ToolTip = string.Join("\n", items.Select(item => item.Tip));
        AutomationProperties.SetName(this, Loc.T("配额环 ", "Quota rings ") + ToolTip);
    }

    // Lays items out vertically (one item per line) for the side-edge column.
    public void Stack(double gap)
    {
        _lineGap = Math.Max(0, gap);
        double maxW = ItemWidths.Count == 0 ? 0 : ItemWidths.Max();
        PreferredWidth = maxW;
        Width = maxW;
        Height = _items.Count == 0 ? RowHeight : _items.Count * RowHeight + (_items.Count - 1) * _lineGap;

        int childIndex = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            double y = i * (RowHeight + _lineGap);
            double startX = Math.Max(0, Math.Round((maxW - ItemWidths[i]) / 2));
            var ring = Children[childIndex++];
            SetLeft(ring, startX);
            SetTop(ring, y + (RowHeight - _ringSize) / 2);
            if (_items[i].HasDetail && childIndex < Children.Count)
            {
                var label = (FrameworkElement)Children[childIndex++];
                SetLeft(label, startX + _ringSize + _textGap);
                SetTop(label, y + (RowHeight - label.DesiredSize.Height) / 2);
            }
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Text, () => AutomationProperties.GetName(this).Replace("\n", Loc.T("；", "; ")));
}
