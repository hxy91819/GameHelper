using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameHelper.Core.Models;
using GameHelper.Desktop;

namespace GameHelper.Tests;

public sealed class DesktopShelfTests
{
    private static LibraryGameItem Game(GameInstallationState state, string target = @"C:\Games\a.exe", long minutes = 0) => new(new LibraryGame
    {
        Config = new() { DataKey = "a", DisplayName = "游戏 A", Executable = @"C:\Games\a.exe", Launch = target.Length == 0 ? null : new() { Target = target } },
        TotalMinutes = minutes, Installation = new(state, "test")
    });

    [Theory]
    [InlineData(GameInstallationState.Installed, "")]
    [InlineData(GameInstallationState.Unknown, "")]
    [InlineData(GameInstallationState.Missing, "不在本机")]
    public void OnlyAConfirmedMissingProgramIsMarkedAsAway(GameInstallationState state, string expected)
    {
        var game = Game(state);
        Assert.Equal(expected, game.PresenceLabel);
        Assert.Equal(expected.Length > 0, game.CannotStart);
        if (expected.Length > 0) Assert.Contains("游玩记录仍然保留", game.LaunchHint);
    }

    [Fact]
    public void RunningGameIsNeverMarkedAsAway()
    {
        var game = new LibraryGameItem(new LibraryGame
        { Config = new() { DataKey = "a", Executable = "a.exe" }, State = "运行中", Installation = new(GameInstallationState.Missing, "test"),
            Processes = [new("a", Guid.NewGuid(), 1, new DateTime(2026, 1, 1))] });
        Assert.True(game.IsRunning);
        Assert.False(game.CannotStart);
    }

    [Fact]
    public void ShelvesBreakByClosedWidthAndKeepRoomForTheOpenBook()
    {
        var widths = Enumerable.Repeat(40d, 30).ToArray();
        var rows = SpineShelfPanel.Break(widths, 600);
        Assert.Equal(30, rows.Sum(row => row.Count));
        foreach (var (start, count) in rows)
        {
            Assert.True(count > 0);
            var opened = widths.Skip(start).Take(count).Sum() + (count - 1) * SpineShelfPanel.Gap - 40 + GameSpine.OpenWidth;
            Assert.True(opened <= 600, $"Opening a book needs {opened}");
        }
        Assert.Empty(SpineShelfPanel.Break([], 600));
        Assert.Equal(3, SpineShelfPanel.Break([500, 500, 500], 100).Count);
    }

    [Fact]
    public void SpineGrowsWithPlaytimeAndStopsBeforeFillingTheShelf()
    {
        Assert.Equal(32, GameSpine.WidthFor(0));
        Assert.True(GameSpine.WidthFor(20 * 60) > GameSpine.WidthFor(60));
        Assert.Equal(112, GameSpine.WidthFor(1000 * 60));
    }

    [Fact]
    public void VerticalMovesPickTheNearestBookOnTheNextShelf()
    {
        Rect[] books = [new(0, 20, 40, 200), new(43, 0, 154, 220), new(200, 20, 40, 200), new(0, 260, 100, 200), new(103, 260, 60, 200)];
        Assert.Equal(4, ShelfNavigation.Vertical(books, 1, down: true));
        Assert.Equal(1, ShelfNavigation.Vertical(books, 4, down: false));
        Assert.Equal(0, ShelfNavigation.Vertical(books, 0, down: false));
        Assert.Equal(3, ShelfNavigation.Vertical(books, 3, down: true));
        Assert.Equal(-1, ShelfNavigation.Vertical([], 0, down: true));
    }

    [Fact]
    public void VerticalTitleStacksChineseAndKeepsLatinWordsWhole()
    {
        var tokens = VerticalTitle.Tokenize("丝之歌 Silk Song 2");
        Assert.Equal(["丝", "之", "歌", " ", "Silk ", "Song ", "2"], tokens.Select(token => token.Text));
        Assert.Equal([true, true, true, false, false, false, false], tokens.Select(token => token.Upright));
        var columns = VerticalTitle.Layout(tokens, token => token.Text.Length * 10, 60, 1);
        Assert.True(Assert.Single(columns).Trimmed);
        Assert.False(VerticalTitle.Layout(tokens, token => token.Text.Length * 10, 400, 1)[0].Trimmed);
    }

    [Fact]
    public void EveryHueKeepsSpineLetteringReadable()
    {
        for (var hue = 0; hue < 360; hue += 10)
            foreach (var light in new[] { .1, .5, .95 })
                Assert.True(Contrast(new GamePalette(light, .2, hue).Spine.Color, Color.FromRgb(0xF6, 0xF6, 0xF3)) >= 4.5, $"hue {hue}, light {light}");
    }

    [Fact]
    public void VeilKeepsSpineLetteringReadableOverAnyCoverBrightness()
    {
        for (var hue = 0; hue < 360; hue += 30)
            foreach (var veil in new[] { .1, .5, .9 }.Select(light => new GamePalette(light, .2, hue).Veil.Color))
                for (var grey = 0; grey <= 255; grey += 15)
                {
                    var tone = (byte)grey;
                    var opacity = SpineArt.VeilFor(SpineArt.Luminance(tone, tone, tone), veil);
                    byte Mix(byte ground) => (byte)Math.Round(tone * (1 - opacity) + ground * opacity);
                    Assert.True(Contrast(Color.FromRgb(Mix(veil.R), Mix(veil.G), Mix(veil.B)), Color.FromRgb(0xF6, 0xF6, 0xF3)) >= 4.5, $"hue {hue}, grey {grey}");
                }
    }

    [Fact]
    public void ShortTitlesLeaveMoreOfTheCoverClear()
    {
        var room = new Size(26, 120);
        var brief = VerticalTitle.Measure("破晓传说", room, 13, 1, false);
        Assert.InRange(brief, 40, 80);
        Assert.Equal(room.Height, VerticalTitle.Measure("一个长到无论如何都放不进书脊的游戏名字", room, 13, 1, false));
    }

    [Fact]
    public void PaletteFollowsTheDominantPosterColourAndLeavesGreyAlone()
    {
        static BitmapSource Solid(byte red, byte green, byte blue)
        {
            var pixels = Enumerable.Range(0, 20 * 30).SelectMany(_ => new byte[] { blue, green, red, 255 }).ToArray();
            var bitmap = BitmapSource.Create(20, 30, 96, 96, PixelFormats.Bgr32, null, pixels, 80); bitmap.Freeze(); return bitmap;
        }
        var red = GamePalette.FromPoster(Solid(200, 30, 30))!.Mark.Color;
        Assert.True(red.R > red.G + 50 && red.R > red.B + 50);
        var grey = GamePalette.FromPoster(Solid(120, 120, 120))!.Mark.Color;
        Assert.InRange(Math.Max(grey.R, Math.Max(grey.G, grey.B)) - Math.Min(grey.R, Math.Min(grey.G, grey.B)), 0, 12);
        Assert.Null(GamePalette.FromPoster(null));
        Assert.Equal(GamePalette.Fallback("Game").Mark.Color, GamePalette.Fallback("game").Mark.Color);
    }

    private static double Contrast(Color a, Color b)
    {
        static double L(Color c) { static double S(byte v) { var x = v / 255d; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); } return .2126 * S(c.R) + .7152 * S(c.G) + .0722 * S(c.B); }
        var x = L(a); var y = L(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }
}
