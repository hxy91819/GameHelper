using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GameHelper.Desktop;

/// <summary>A game as a book on the shelf: thicker with playtime, cover-forward when selected, an empty slot when not on this machine.</summary>
public sealed class GameSpine : FrameworkElement
{
    internal const double SpineHeight = 212, OpenHeight = 231, OpenWidth = 154;
    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(GameSpine),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (target, args) => ((GameSpine)target).Animate((bool)args.NewValue)));
    private static readonly DependencyProperty OpennessProperty = DependencyProperty.Register("Openness", typeof(double), typeof(GameSpine),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    private LibraryGameItem? _game;

    public GameSpine()
    {
        DataContextChanged += (_, args) => Observe(args.NewValue as LibraryGameItem);
        Loaded += (_, _) => Observe(DataContext as LibraryGameItem);
        Unloaded += (_, _) => Observe(null);
    }

    /// <summary>Width grows by about a finger per twenty hours and stops before one game fills a shelf.</summary>
    internal static double WidthFor(long minutes) => Math.Round(Math.Min(112, 32 + minutes / 60d * 1.15));

    private void Observe(LibraryGameItem? game)
    {
        if (ReferenceEquals(_game, game)) return;
        if (_game is not null) PropertyChangedEventManager.RemoveHandler(_game, OnGameChanged, string.Empty);
        _game = game;
        if (game is not null) PropertyChangedEventManager.AddHandler(game, OnGameChanged, string.Empty);
        InvalidateMeasure(); InvalidateVisual();
    }

    private void OnGameChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LibraryGameItem.SpineWidth)) InvalidateMeasure();
        if (args.PropertyName is nameof(LibraryGameItem.SpineWidth) or nameof(LibraryGameItem.Name) or nameof(LibraryGameItem.CoverArtwork)
            or nameof(LibraryGameItem.Palette) or nameof(LibraryGameItem.PresenceLabel) or nameof(LibraryGameItem.IsRunning)) InvalidateVisual();
    }

    private void Animate(bool open)
    {
        var target = open ? 1d : 0d;
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation) { BeginAnimation(OpennessProperty, null); SetValue(OpennessProperty, target); return; }
        BeginAnimation(OpennessProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(190)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var openness = (double)GetValue(OpennessProperty);
        var width = _game?.SpineWidth ?? 32;
        return new(width + (OpenWidth - width) * openness, SpineHeight + (OpenHeight - SpineHeight) * openness);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_game is not { } game || ActualWidth < 2) return;
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        var clip = new RectangleGeometry(bounds, IsOpen ? 5 : 3, IsOpen ? 5 : 3);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Brushes.Transparent, null, bounds);
        var away = game.PresenceLabel.Length > 0;
        // Only a game with neither program nor cover is an empty slot; a known cover is always worth showing.
        var empty = away && game.CoverArtwork is null;
        dc.PushClip(clip);
        if (IsOpen) DrawCover(dc, game, bounds, away, empty, dpi);
        else DrawSpine(dc, game, bounds, away, empty, dpi);
        dc.Pop();
        if (empty)
            dc.DrawRoundedRectangle(null, new Pen(StatisticsDrawing.Brush("StrongBorder"), 1.2) { DashStyle = new DashStyle([3, 3], 0) },
                new Rect(.6, .6, Math.Max(0, ActualWidth - 1.2), Math.Max(0, ActualHeight - 1.2)), IsOpen ? 5 : 3, IsOpen ? 5 : 3);
    }

    private static void DrawImage(DrawingContext dc, ImageSource image, Rect area, double cropY)
    {
        var scale = Math.Max(area.Width / image.Width, area.Height / image.Height);
        double width = image.Width * scale, height = image.Height * scale;
        dc.PushClip(new RectangleGeometry(area));
        dc.DrawImage(image, new Rect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) * cropY, width, height));
        dc.Pop();
    }

    private void DrawCover(DrawingContext dc, LibraryGameItem game, Rect bounds, bool away, bool empty, double dpi)
    {
        if (empty) dc.DrawRectangle(StatisticsDrawing.Brush("Sidebar"), null, bounds);
        else dc.DrawRectangle(game.Palette.Spine, null, bounds);
        if (game.CoverArtwork is { Width: > 0, Height: > 0 } cover) DrawImage(dc, cover, bounds, .5);
        else
        {
            var title = Horizontal(game.Name, 18, empty ? StatisticsDrawing.Brush("Muted") : Brushes.White, dpi);
            title.MaxTextWidth = Math.Max(20, bounds.Width - 28); title.MaxTextHeight = Math.Max(20, bounds.Height - 60); title.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(title, new Point(14, 14));
        }
        if (away) Badge(dc, game.PresenceLabel, bounds, StatisticsDrawing.Brush("TooltipSurface"), StatisticsDrawing.Brush("TextPrimary"), dpi);
        else if (game.IsRunning) Badge(dc, "正在玩", bounds, RunningSurface, RunningInk, dpi);
    }

    private static readonly Brush RunningSurface = ConsoleModeVisuals.Brush("#17352A"), RunningInk = ConsoleModeVisuals.Brush("#A9ECC5"),
        SpineInk = ConsoleModeVisuals.Brush("#F6F6F3"), Light = ConsoleModeVisuals.Brush("#33FFFFFF"), Shade = ConsoleModeVisuals.Brush("#4D000000"), Resting = ConsoleModeVisuals.Brush("#59000000");

    /// <summary>Art always keeps this much of the top clear; lettering gets the rest and gives back what it does not use.</summary>
    private const double ClearArt = 62, Footer = 27, Blend = 34;

    private void DrawSpine(DrawingContext dc, LibraryGameItem game, Rect bounds, bool away, bool empty, double dpi)
    {
        var ink = empty ? StatisticsDrawing.Brush("Muted") : SpineInk;
        var wide = bounds.Width > 54;
        var size = wide ? 15d : 13;
        var footer = game.Hours >= .5 ? Footer : 10;
        var cover = game.CoverArtwork is { Width: > 0, Height: > 0 } image ? image : null;
        // Without art the title starts at the top like on a cloth-bound book.
        var room = new Size(Math.Max(0, bounds.Width - 6), Math.Max(0, bounds.Height - footer - (cover is null ? 14 : ClearArt)));
        var length = Math.Min(room.Height, VerticalTitle.Measure(game.Name, room, size, dpi, wide) + 2);
        var top = cover is null ? 14 : bounds.Height - footer - length;
        if (!empty)
        {
            dc.DrawRectangle(game.Palette.Spine, null, bounds);
            if (cover is not null) DrawStrip(dc, game, cover, bounds, top);
            if (away) dc.DrawRectangle(Resting, null, bounds);
            dc.DrawRectangle(Light, null, new Rect(0, 0, 1, bounds.Height));
            dc.DrawRectangle(Shade, null, new Rect(bounds.Width - 1, 0, 1, bounds.Height));
            if (game.IsRunning) dc.DrawRectangle(ConsoleModeVisuals.Brush("#6FE0A0"), null, new Rect(0, bounds.Height - 4, bounds.Width, 4));
        }
        VerticalTitle.Draw(dc, game.Name, new Rect(3, top, room.Width, cover is null ? room.Height : length), size, ink, dpi, wide);
        if (game.Hours >= .5)
        {
            var hours = new FormattedText(Math.Round(game.Hours).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Bahnschrift, Segoe UI"), 12, ink, dpi);
            dc.DrawText(hours, new Point((bounds.Width - hours.Width) / 2, bounds.Height - 23));
        }
    }

    /// <summary>The cover runs the full height of the book; a veil in its own hue deepens just enough behind the lettering.</summary>
    private static void DrawStrip(DrawingContext dc, LibraryGameItem game, ImageSource cover, Rect bounds, double lettering)
    {
        var scale = Math.Max(bounds.Width / cover.Width, bounds.Height / cover.Height);
        double width = cover.Width * scale, height = cover.Height * scale, share = Math.Min(1, bounds.Width / width);
        dc.DrawImage(cover, new Rect((bounds.Width - width) / 2, (bounds.Height - height) / 2, width, height));
        var veil = game.Palette.Veil.Color;
        var edge = Math.Clamp((lettering - 4) / bounds.Height, .01, 1);
        var opacity = game.SpineArt?.VeilFor(share, edge, veil) ?? .9;
        var clear = Color.FromArgb(0, veil.R, veil.G, veil.B);
        // One brush across the whole book: separate fills would leave a visible seam at fractional scaling.
        var brush = new LinearGradientBrush(new GradientStopCollection
        { new(clear, Math.Max(0, edge - Blend / bounds.Height)), new(Color.FromArgb((byte)Math.Round(opacity * 255), veil.R, veil.G, veil.B), edge) }, 90);
        brush.Freeze();
        dc.DrawRectangle(brush, null, bounds);
    }

    private static FormattedText Horizontal(string text, double size, Brush brush, double dpi) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, brush, dpi);

    private static void Badge(DrawingContext dc, string text, Rect bounds, Brush surface, Brush ink, double dpi)
    {
        var label = Horizontal(text, 12, ink, dpi);
        dc.DrawRoundedRectangle(surface, null, new Rect(8, bounds.Height - label.Height - 14, label.Width + 16, label.Height + 6), 4, 4);
        dc.DrawText(label, new Point(16, bounds.Height - label.Height - 11));
    }
}
