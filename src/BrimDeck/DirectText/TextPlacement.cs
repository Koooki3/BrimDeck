using System.Windows;
using System.Windows.Media;

namespace BrimDeck;

// Layout can move an already arranged visual. Render transforms can also change between layouts.
// Listen while the visual is on screen, without requesting composition frames while it is idle.
internal sealed class TextPlacement
{
    private readonly FrameworkElement _element;
    private readonly List<Transform> _transforms = [];
    private PixelGrid? _last;

    internal TextPlacement(FrameworkElement element)
    {
        _element = element;
        element.Loaded += (_, _) => Attach();
        element.Unloaded += (_, _) =>
        {
            element.LayoutUpdated -= LayoutChanged;
            foreach (var transform in _transforms) transform.Changed -= TransformChanged;
            _transforms.Clear();
            _last = null;
        };
        if (element.IsLoaded) Attach();
    }

    private void Attach()
    {
        _element.LayoutUpdated -= LayoutChanged;
        _element.LayoutUpdated += LayoutChanged;
        LayoutChanged(null, EventArgs.Empty);
        _element.InvalidateVisual();
    }

    internal PixelGrid At(double dpi)
    {
        var grid = PixelGrid.Of(_element, dpi, _last);
        _last = grid;
        return grid;
    }

    private void LayoutChanged(object? sender, EventArgs e)
    {
        int index = 0;
        for (Visual? visual = _element; visual != null; visual = VisualTreeHelper.GetParent(visual) as Visual)
        {
            if (VisualTreeHelper.GetTransform(visual) is not { IsFrozen: false } transform) continue;
            if (index == _transforms.Count || _transforms[index] != transform)
            {
                DropAfter(index);
                _transforms.Add(transform);
                transform.Changed += TransformChanged;
            }
            index++;
        }
        DropAfter(index);
        Check();
    }

    private void DropAfter(int index)
    {
        for (int i = _transforms.Count - 1; i >= index; i--)
        {
            _transforms[i].Changed -= TransformChanged;
            _transforms.RemoveAt(i);
        }
    }

    private void TransformChanged(object? sender, EventArgs e)
    {
        if (sender is Transform { HasAnimatedProperties: false }) Check();
    }
    private void Check()
    {
        if (_last is { } last && !_transforms.Any(transform => transform.HasAnimatedProperties) && last != PixelGrid.Of(_element, VisualTreeHelper.GetDpi(_element).PixelsPerDip))
            _element.InvalidateVisual();
    }
}
