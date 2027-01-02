using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GameHelper.Desktop;

/// <summary>Stands books on wooden boards. Row breaks use closed widths, so opening a book never reshuffles the shelves.</summary>
public sealed class SpineShelfPanel : Panel
{
    internal const double Gap = 3, RowHeight = 239, BoardHeight = 9, RowSpacing = 20;
    /// <summary>Room kept free on every shelf for the one book that is turned cover-forward.</summary>
    private const double OpenReserve = GameSpine.OpenWidth - 32;
    private readonly List<(int Start, int Count)> _rows = [];

    internal static IReadOnlyList<(int Start, int Count)> Break(IReadOnlyList<double> widths, double available)
    {
        var limit = Math.Max(GameSpine.OpenWidth, available - OpenReserve);
        var rows = new List<(int, int)>();
        var start = 0; double used = 0;
        for (var index = 0; index < widths.Count; index++)
        {
            if (index > start && used + widths[index] > limit) { rows.Add((start, index - start)); start = index; used = 0; }
            used += widths[index] + Gap;
        }
        if (widths.Count > start) rows.Add((start, widths.Count - start));
        return rows;
    }

    private static double ClosedWidth(UIElement child) =>
        (child as FrameworkElement)?.DataContext is LibraryGameItem game ? game.SpineWidth : child.DesiredSize.Width;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, RowHeight));
        _rows.Clear();
        _rows.AddRange(Break(InternalChildren.Cast<UIElement>().Select(ClosedWidth).ToArray(), availableSize.Width));
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width
            : _rows.Count == 0 ? 0 : _rows.Max(row => InternalChildren.Cast<UIElement>().Skip(row.Start).Take(row.Count).Sum(child => child.DesiredSize.Width + Gap));
        return new(width, _rows.Count * (RowHeight + BoardHeight + RowSpacing));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        foreach (var (start, count) in _rows)
        {
            double x = 2;
            for (var index = start; index < start + count; index++)
            {
                var child = InternalChildren[index];
                child.Arrange(new Rect(x, top + RowHeight - child.DesiredSize.Height, child.DesiredSize.Width, child.DesiredSize.Height));
                x += child.DesiredSize.Width + Gap;
            }
            top += RowHeight + BoardHeight + RowSpacing;
        }
        InvalidateVisual();
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        for (var row = 0; row < _rows.Count; row++)
            dc.DrawRectangle(ThemeBrushes.Get("ShelfBoard"), null,
                new Rect(0, row * (RowHeight + BoardHeight + RowSpacing) + RowHeight, ActualWidth, BoardHeight));
    }
}

/// <summary>Up and down follow what the eye sees, across groups and rows of unequal width.</summary>
internal static class ShelfNavigation
{
    internal static int Vertical(IReadOnlyList<Rect> items, int current, bool down)
    {
        if (current < 0 || current >= items.Count) return items.Count == 0 ? -1 : 0;
        var from = items[current]; var center = from.Left + from.Width / 2;
        // Books in a row share a bottom edge; posters share both edges.
        var candidates = Enumerable.Range(0, items.Count).Where(index => down ? items[index].Bottom > from.Bottom + 1 : items[index].Bottom < from.Bottom - 1).ToArray();
        if (candidates.Length == 0) return current;
        var edge = down ? candidates.Min(index => items[index].Bottom) : candidates.Max(index => items[index].Bottom);
        return candidates.Where(index => Math.Abs(items[index].Bottom - edge) < 1).MinBy(index => Math.Abs(items[index].Left + items[index].Width / 2 - center));
    }
}
