using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using GameHelper.Core.Models;

namespace GameHelper.Desktop;

internal sealed record PlaySegment(string? DataKey, string Name, long Minutes, Brush Fill);
internal sealed record PlayDay(DateOnly Date, long Minutes, IReadOnlyList<PlaySegment> Segments);

/// <summary>The last seven days, each column stacked from the games that filled it.</summary>
public sealed class WeekStrip : FrameworkElement
{
    private const double LabelHeight = 18;
    private IReadOnlyList<PlayDay> _days = [];
    private readonly ChartTooltip _tooltip = new();
    public event EventHandler<string>? GameSelected;

    public WeekStrip()
    {
        Unloaded += (_, _) => _tooltip.Hide();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _tooltip.Hide(); };
        DataContextChanged += (_, args) =>
        {
            if (args.OldValue is LibraryViewModel old) old.PropertyChanged -= OnModelChanged;
            if (args.NewValue is LibraryViewModel model) model.PropertyChanged += OnModelChanged;
            Refresh();
        };
    }
    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) { if (args.PropertyName == nameof(LibraryViewModel.WeekDays)) Refresh(); }
    private void Refresh() { _days = (DataContext as LibraryViewModel)?.WeekDays ?? []; _tooltip.Hide(); InvalidateVisual(); }

    private IEnumerable<(Rect Area, PlayDay Day, PlaySegment Segment)> Blocks()
    {
        if (_days.Count == 0) yield break;
        var pitch = ActualWidth / _days.Count;
        var plot = Math.Max(0, ActualHeight - LabelHeight);
        // Two hours is a full evening; quieter weeks should look quiet rather than stretch to the top.
        var scale = plot / Math.Max(120d, _days.Max(day => day.Minutes));
        for (var index = 0; index < _days.Count; index++)
        {
            var bottom = plot;
            foreach (var segment in _days[index].Segments)
            {
                var height = Math.Max(3, segment.Minutes * scale);
                yield return (new Rect(index * pitch + 2.5, Math.Max(0, bottom - height), Math.Max(1, pitch - 5), height), _days[index], segment);
                bottom -= height + 1;
            }
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        foreach (var (area, _, segment) in Blocks()) dc.DrawRoundedRectangle(segment.Fill, null, area, 2, 2);
        for (var index = 0; index < _days.Count; index++)
        {
            var label = index == _days.Count - 1 ? "今" : "日一二三四五六"[(int)_days[index].Date.DayOfWeek].ToString();
            StatisticsDrawing.Text(this, dc, label, (index + .5) * ActualWidth / _days.Count - 6, ActualHeight - LabelHeight + 2, 12, StatisticsDrawing.Muted);
        }
    }

    private (Rect Area, PlayDay Day, PlaySegment Segment)? Hit(Point point)
    {
        foreach (var block in Blocks()) if (block.Area.Contains(point)) return block;
        return null;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (Hit(point) is not { } block) { Cursor = null; _tooltip.Hide(); return; }
        Cursor = block.Segment.DataKey is null ? null : Cursors.Hand;
        _tooltip.Show(this, $"{block.Segment.Name}\n{block.Day.Date:M月d日} · {StatisticsViewModel.Duration(block.Segment.Minutes)}", point);
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _tooltip.Hide(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (Hit(e.GetPosition(this))?.Segment.DataKey is { } key) GameSelected?.Invoke(this, key);
    }
}

/// <summary>Each finished session of one game as a bar, oldest first.</summary>
public sealed class SessionBars : FrameworkElement
{
    public static readonly DependencyProperty SessionsProperty = DependencyProperty.Register(nameof(Sessions), typeof(IReadOnlyList<RatedSession>), typeof(SessionBars),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (target, _) => ((SessionBars)target)._tooltip.Hide()));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(SessionBars),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<RatedSession>? Sessions { get => (IReadOnlyList<RatedSession>?)GetValue(SessionsProperty); set => SetValue(SessionsProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    private readonly ChartTooltip _tooltip = new();
    public SessionBars()
    {
        Unloaded += (_, _) => _tooltip.Hide();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _tooltip.Hide(); };
    }
    private double Pitch => Sessions is { Count: > 0 } sessions ? Math.Min(24, ActualWidth / sessions.Count) : 0;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Sessions is not { Count: > 0 } sessions) return;
        var longest = Math.Max(60d, sessions.Max(session => session.Minutes));
        for (var index = 0; index < sessions.Count; index++)
        {
            var height = Math.Max(3, sessions[index].Minutes / longest * (ActualHeight - 1));
            dc.DrawRoundedRectangle(Fill, null, new Rect(index * Pitch, ActualHeight - 1 - height, Math.Max(2, Pitch - 2), height), 1.5, 1.5);
        }
        dc.DrawRectangle(StatisticsDrawing.Brush("Border"), null, new Rect(0, ActualHeight - 1, ActualWidth, 1));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this); var index = Pitch > 0 ? (int)(point.X / Pitch) : -1;
        if (Sessions is not { } sessions || index < 0 || index >= sessions.Count) { _tooltip.Hide(); return; }
        var session = sessions[index];
        _tooltip.Show(this, $"{PlayBarsTime.Local(session.Start):yyyy/MM/dd HH:mm}\n{StatisticsViewModel.Duration(session.Minutes)}{(session.Rating is { } rating ? " · " + new string('★', rating.Stars) : "")}", point);
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _tooltip.Hide(); }
}

internal static class PlayBarsTime
{
    /// <summary>History without a time zone already is local time; converting it again would shift late sessions into the next day.</summary>
    internal static DateTime Local(DateTime value) => value.Kind == DateTimeKind.Utc ? value.ToLocalTime() : value;
}

public sealed record JournalTag(string Name, bool IsOn);
