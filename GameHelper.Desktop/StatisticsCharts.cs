using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using GameHelper.Core.Models;

namespace GameHelper.Desktop;

internal static class StatisticsDrawing
{
    public static Brush Muted => Brush("Muted");
    public static Brush Brush(string key) => ThemeBrushes.Get(key);
    public static void Text(FrameworkElement owner, DrawingContext dc, string text, double x, double y, double size, Brush brush)
        => dc.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(owner).PixelsPerDip), new Point(x, y));
}

/// <summary>Hover popup for custom-drawn charts. FrameworkElement.ToolTip only opens on mouse enter, so the charts drive this popup themselves.</summary>
internal sealed class ChartTooltip
{
    private readonly Popup _popup = new() { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Relative, IsHitTestVisible = false };
    private readonly Border _bubble;
    private readonly TextBlock _text;
    private bool _open;
    private Window? _window;

    public ChartTooltip()
    {
        _text = new TextBlock { Foreground = ThemeBrushes.Get("TextPrimary"), FontSize = 12 };
        _bubble = new Border
        {
            Background = StatisticsDrawing.Brush("TooltipSurface"),
            BorderBrush = StatisticsDrawing.Brush("StrongBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 1, Opacity = .35, Color = Colors.Black },
            Child = _text,
            IsHitTestVisible = false
        };
        _popup.Child = _bubble;
    }

    public void Show(FrameworkElement owner, string text, Point position)
    {
        _text.Foreground = ThemeBrushes.Get("TextPrimary");
        _bubble.Background = ThemeBrushes.Get("TooltipSurface");
        _bubble.BorderBrush = ThemeBrushes.Get("StrongBorder");
        _text.Text = text;
        _popup.PlacementTarget = owner;
        _bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _bubble.DesiredSize;
        var limitWidth = owner.ActualWidth;
        var limitHeight = owner.ActualHeight;
        if (Window.GetWindow(owner) is { } window)
        {
            if (!ReferenceEquals(_window, window))
            {
                if (_window is not null) _window.Deactivated -= OnOwnerDeactivated;
                _window = window;
                window.Deactivated += OnOwnerDeactivated;
            }
            var origin = owner.TranslatePoint(new Point(0, 0), window);
            limitWidth = window.ActualWidth - origin.X;
            limitHeight = window.ActualHeight - origin.Y;
        }
        var x = position.X + 14;
        if (x + size.Width > limitWidth - 4) x = position.X - size.Width - 14;
        var y = position.Y + 18;
        if (y + size.Height > limitHeight - 4) y = position.Y - size.Height - 12;
        _popup.HorizontalOffset = Math.Max(0, x);
        _popup.VerticalOffset = Math.Max(0, y);
        if (_open) return;
        _popup.IsOpen = true;
        _open = true;
    }

    public void Hide()
    {
        if (!_open) return;
        _popup.IsOpen = false;
        _open = false;
    }

    private void OnOwnerDeactivated(object? sender, EventArgs e) => Hide();
}

public sealed class PlaytimeTrendChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IReadOnlyList<DashboardBucket>),
        typeof(PlaytimeTrendChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnPointsChanged));
    public IReadOnlyList<DashboardBucket>? Points { get => (IReadOnlyList<DashboardBucket>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    private const double Left = 44;
    private readonly ChartTooltip _tooltip = new();

    public PlaytimeTrendChart()
    {
        Unloaded += (_, _) => _tooltip.Hide();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _tooltip.Hide(); };
    }

    private static void OnPointsChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) => ((PlaytimeTrendChart)target)._tooltip.Hide();

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var points = Points;
        if (points is null || points.Count == 0 || ActualWidth < 80 || ActualHeight < 60) return;
        var plotHeight = ActualHeight - 27;
        var max = Math.Max(60, points.Max(point => point.Minutes));
        var ceiling = Math.Ceiling(max / 60d) * 60;
        for (var level = 0; level <= 2; level++)
        {
            var y = plotHeight * level / 2;
            dc.DrawLine(new Pen(StatisticsDrawing.Brush("ChartGrid"), 1), new Point(Left, y), new Point(ActualWidth, y));
            StatisticsDrawing.Text(this, dc, $"{ceiling / 60 * (2 - level) / 2:0.#}h", 0, Math.Max(0, y - 8), 10, StatisticsDrawing.Muted);
        }
        var pitch = (ActualWidth - Left) / points.Count;
        var width = Math.Max(2, Math.Min(25, pitch * .65));
        var gradient = StatisticsDrawing.Brush("ChartBarEnd");
        for (var index = 0; index < points.Count; index++)
        {
            var height = points[index].Minutes / ceiling * plotHeight;
            if (height > 0) dc.DrawRoundedRectangle(index == points.Count - 1 ? StatisticsDrawing.Brush("ChartRecent") : gradient, null,
                new Rect(Left + index * pitch + (pitch - width) / 2, plotHeight - height, width, height), 4, 4);
            var step = Math.Max(1, (int)Math.Ceiling(points.Count / 7d));
            if (index % step == 0 || index == points.Count - 1)
                StatisticsDrawing.Text(this, dc, points[index].Label, Math.Min(ActualWidth - 32, Left + index * pitch), plotHeight + 9, 10, StatisticsDrawing.Muted);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        if (Points is not { Count: > 0 } points || ActualWidth < 80 || ActualHeight < 60
            || position.X < Left || position.Y > ActualHeight - 27)
        {
            _tooltip.Hide();
            return;
        }
        var index = (int)((position.X - Left) / ((ActualWidth - Left) / points.Count));
        if (index < 0 || index >= points.Count) { _tooltip.Hide(); return; }
        var point = points[index];
        var label = point.Start == point.End ? $"{point.Start:yyyy/MM/dd}" : $"{point.Start:yyyy年M月}";
        _tooltip.Show(this, $"{label}\n{(point.Minutes == 0 ? "无游玩记录" : StatisticsViewModel.Duration(point.Minutes))}", position);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _tooltip.Hide();
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        _tooltip.Hide();
    }
}

public sealed class PlaytimeCalendar : FrameworkElement
{
    public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(nameof(Days), typeof(IReadOnlyList<DashboardDay>),
        typeof(PlaytimeCalendar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure, OnDaysChanged));
    public IReadOnlyList<DashboardDay>? Days { get => (IReadOnlyList<DashboardDay>?)GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public event EventHandler<DateOnly>? DaySelected;
    public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(nameof(SelectedDate), typeof(DateOnly?), typeof(PlaytimeCalendar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public DateOnly? SelectedDate { get => (DateOnly?)GetValue(SelectedDateProperty); set => SetValue(SelectedDateProperty, value); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (Days is { } days && _hovered >= 0 && _hovered < days.Count) DaySelected?.Invoke(this, days[_hovered].Date);
    }
    private readonly ChartTooltip _tooltip = new();
    private int _hovered = -1;

    public PlaytimeCalendar()
    {
        DataContextChanged += (_, args) =>
        {
            if (args.OldValue is StatisticsViewModel old) old.PropertyChanged -= OnMarksChanged;
            if (args.NewValue is StatisticsViewModel model) model.PropertyChanged += OnMarksChanged;
        };
        Unloaded += (_, _) => _tooltip.Hide();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _tooltip.Hide(); };
    }

    private CalendarMark? MarkFor(int index) => (DataContext as StatisticsViewModel)?.CalendarMarks is { } marks && index < marks.Count ? marks[index] : null;
    /// <summary>Seven rows at the current column pitch, so a wide page gets larger days instead of blank space.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = Math.Max(1, Math.Ceiling(((Days?.Count ?? 371) + Leading) / 7d));
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 34 + columns * 17;
        return new(width, 25 + 7 * Math.Min(22, Math.Max(0, width - 34) / columns));
    }

    private static void OnDaysChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var calendar = (PlaytimeCalendar)target;
        calendar.SetHovered(-1);
        calendar._tooltip.Hide();
    }

    private double Pitch => Math.Min(22, Math.Max(0, ActualWidth - 34) / Math.Max(1, Math.Ceiling(((Days?.Count ?? 0) + Leading) / 7d)));
    private int Leading => Days is { Count: > 0 } days ? ((int)days[0].Date.DayOfWeek + 6) % 7 : 0;

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Days is not { Count: > 0 } days || Pitch < 3) return;
        for (var weekday = 0; weekday < 7; weekday += 2)
            StatisticsDrawing.Text(this, dc, new[] { "一", "二", "三", "四", "五", "六", "日" }[weekday], 0, 23 + weekday * Pitch, 9, StatisticsDrawing.Muted);
        var lastMonth = -1;
        for (var index = 0; index < days.Count; index++)
        {
            var day = days[index];
            var column = (index + Leading) / 7;
            var row = (index + Leading) % 7;
            if (row == 0 && day.Date.Month != lastMonth)
            {
                // A leading sliver of a month has no room for its own label beside the next one.
                var sliver = lastMonth == -1 && index + 14 < days.Count && days[index + 14].Date.Month != day.Date.Month;
                if (!sliver) StatisticsDrawing.Text(this, dc, day.Date.ToString("M月"), 30 + column * Pitch, 0, 10, StatisticsDrawing.Muted);
                lastMonth = day.Date.Month;
            }
            var area = new Rect(30 + column * Pitch, 23 + row * Pitch, Pitch - 3, Pitch - 3);
            dc.DrawRoundedRectangle(StatisticsDrawing.Brush("CalendarZero"), null, area, 2, 2);
            if (day.Sessions > 0 && MarkFor(index) is { } mark)
            {
                dc.PushOpacity(mark.Opacity); dc.DrawRoundedRectangle(mark.Fill, null, area, 2, 2); dc.Pop();
            }
            else if (day.Sessions > 0)
            {
                // Opened for less than a minute: worth a trace, not a colour.
                dc.PushOpacity(.45); dc.DrawRoundedRectangle(StatisticsDrawing.Brush("ChartQuiet"), null, area, 2, 2); dc.Pop();
            }
            if (day.Date == SelectedDate) dc.DrawRoundedRectangle(null, new Pen(StatisticsDrawing.Brush("CalendarFocus"), 2), area, 2, 2);
        }
        if (_hovered >= 0 && _hovered < days.Count)
            dc.DrawRoundedRectangle(null, new Pen(StatisticsDrawing.Brush("CalendarFocus"), 1.5),
                new Rect(30 + (_hovered + Leading) / 7 * Pitch - 1, 23 + (_hovered + Leading) % 7 * Pitch - 1, Pitch - 1, Pitch - 1), 3, 3);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pitch = Pitch;
        var position = e.GetPosition(this);
        var column = (int)Math.Floor((position.X - 30) / pitch);
        var row = (int)Math.Floor((position.Y - 23) / pitch);
        var index = column * 7 + row - Leading;
        if (Days is not { Count: > 0 } days || pitch < 3 || column < 0 || row is < 0 or > 6 || index < 0 || index >= days.Count)
        {
            SetHovered(-1);
            _tooltip.Hide();
            return;
        }
        SetHovered(index);
        var day = days[index];
        _tooltip.Show(this, $"{day.Date:yyyy/MM/dd ddd}\n{(day.Sessions == 0 ? "无游玩记录" : $"{day.Sessions} 次 · {StatisticsViewModel.Duration(day.Minutes)}")}{(MarkFor(index) is { Games.Length: > 0 } mark ? "\n" + mark.Games : "")}", position);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(-1);
        _tooltip.Hide();
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        SetHovered(-1);
        _tooltip.Hide();
    }

    private void OnMarksChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    { if (args.PropertyName == nameof(StatisticsViewModel.CalendarMarks)) InvalidateVisual(); }

    private void SetHovered(int index)
    {
        if (_hovered == index) return;
        _hovered = index;
        InvalidateVisual();
    }
}

/// <summary>Twenty-four hours of play with the busiest hour emphasised.</summary>
public sealed class PlaytimeHours : FrameworkElement
{
    public static readonly DependencyProperty HoursProperty = DependencyProperty.Register(nameof(Hours), typeof(IReadOnlyList<long>), typeof(PlaytimeHours),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (target, _) => ((PlaytimeHours)target)._tooltip.Hide()));
    public IReadOnlyList<long>? Hours { get => (IReadOnlyList<long>?)GetValue(HoursProperty); set => SetValue(HoursProperty, value); }
    private const double Axis = 24;
    private readonly ChartTooltip _tooltip = new();
    public PlaytimeHours()
    {
        Unloaded += (_, _) => _tooltip.Hide();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _tooltip.Hide(); };
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Hours is not { Count: 24 } hours || ActualHeight < 50) return;
        var plot = ActualHeight - Axis; var pitch = ActualWidth / 24; var most = Math.Max(1, hours.Max());
        for (var hour = 0; hour < 24; hour++)
        {
            var height = Math.Max(hours[hour] > 0 ? 2 : 0, hours[hour] / (double)most * plot);
            dc.DrawRoundedRectangle(StatisticsDrawing.Brush(hours[hour] == most ? "Accent" : "ChartQuiet"), null, new Rect(hour * pitch, plot - height, Math.Max(1, pitch - 3), height), 2, 2);
            if (hour % 6 == 0) StatisticsDrawing.Text(this, dc, $"{hour} 点", hour * pitch, plot + 7, 11, StatisticsDrawing.Muted);
        }
        dc.DrawRectangle(StatisticsDrawing.Brush("Border"), null, new Rect(0, plot, ActualWidth, 1));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this); var hour = ActualWidth > 0 ? (int)(point.X / (ActualWidth / 24)) : -1;
        if (Hours is not { Count: 24 } hours || hour is < 0 or > 23) { _tooltip.Hide(); return; }
        _tooltip.Show(this, $"{hour} 点到 {hour + 1} 点\n{(hours[hour] == 0 ? "没有玩" : StatisticsViewModel.Duration(hours[hour]))}", point);
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _tooltip.Hide(); }
}

public sealed class PlaytimeShareRing : FrameworkElement
{
    public static readonly DependencyProperty ShareProperty = DependencyProperty.Register(nameof(Share), typeof(double), typeof(PlaytimeShareRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Share { get => (double)GetValue(ShareProperty); set => SetValue(ShareProperty, value); }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var share = double.IsFinite(Share) ? Math.Clamp(Share, 0, 1) : 0;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var extent = Math.Min(ActualWidth, ActualHeight);
        var stroke = Math.Clamp(extent * .08, 4, 7);
        var radius = Math.Max(1, extent / 2 - stroke);
        dc.DrawEllipse(null, new Pen(StatisticsDrawing.Brush("RingTrack"), stroke), center, radius, radius);
        if (share > 0)
        {
            var angle = Math.Min(.99999, share) * Math.PI * 2 - Math.PI / 2;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                context.ArcTo(new Point(center.X + Math.Cos(angle) * radius, center.Y + Math.Sin(angle) * radius),
                    new Size(radius, radius), 0, share > .5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(StatisticsDrawing.Brush("Accent"), stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geometry);
        }
        var text = new FormattedText($"{share:P0}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
            Math.Clamp(extent * .24, 11, 20), StatisticsDrawing.Brush("TextPrimary"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
    }
}
