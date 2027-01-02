using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHelper.Desktop;

/// <summary>One game's colour identity in OKLCH, read from its poster so spines, charts and the calendar agree.</summary>
internal sealed class GamePalette
{
    private const double MaximumChroma = .16;
    private readonly double _light, _chroma, _hue;

    internal GamePalette(double light, double chroma, double hue)
    {
        _light = Math.Clamp(light, 0, 1); _chroma = Math.Clamp(chroma, 0, MaximumChroma); _hue = hue;
        // Spine lettering is always near-white, so the cover lightness is capped for contrast.
        Spine = Frozen(Oklch(Math.Min(.5, _light * .55 + .13), _chroma * .85, _hue));
        Veil = Frozen(Oklch(Math.Min(.3, _light * .25 + .1), _chroma * .6, _hue));
        Mark = Frozen(Oklch(_light * .45 + .32, _chroma, _hue));
    }

    /// <summary>Book cloth behind near-white lettering.</summary>
    internal SolidColorBrush Spine { get; }
    /// <summary>Deep tint of the same hue laid over poster art behind lettering.</summary>
    internal SolidColorBrush Veil { get; }
    /// <summary>Flat data colour for bars and calendar days on either theme.</summary>
    internal SolidColorBrush Mark { get; }
    internal Color Accent(bool lightTheme) => lightTheme
        ? Oklch(.43, _chroma * .7 + .03, _hue) : Oklch(.83, _chroma * .75 + .03, _hue);
    internal Color AccentText(bool lightTheme) => lightTheme ? Colors.White : Oklch(.2, .03, _hue);

    /// <summary>Stable quiet colour for games without a poster, distinct per key but never random between runs.</summary>
    internal static GamePalette Fallback(string key)
    {
        var hash = 17u;
        foreach (var letter in key.ToUpperInvariant()) hash = hash * 31 + letter;
        return new(.42, .045, hash % 360);
    }

    /// <summary>Picks the most present colourful hue; grey posters stay grey instead of inventing a tint.</summary>
    internal static GamePalette? FromPoster(ImageSource? poster)
    {
        if (poster is not BitmapSource { IsFrozen: true, PixelWidth: > 0, PixelHeight: > 0 } source) return null;
        var small = new TransformedBitmap(source, new ScaleTransform(Math.Min(1, 32d / source.PixelWidth), Math.Min(1, 48d / source.PixelHeight)));
        var pixels = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0);
        var stride = pixels.PixelWidth * 4;
        var data = new byte[stride * pixels.PixelHeight];
        pixels.CopyPixels(data, stride, 0);
        const int bins = 24;
        var weight = new double[bins]; var a = new double[bins]; var b = new double[bins]; var light = new double[bins];
        double totalLight = 0; var count = data.Length / 4;
        for (var index = 0; index < data.Length; index += 4)
        {
            var (l, x, y) = Oklab(data[index + 2], data[index + 1], data[index]);
            totalLight += l;
            var chroma = Math.Sqrt(x * x + y * y);
            if (chroma < .03 || l is < .12 or > .95) continue;
            var bin = (int)((Math.Atan2(y, x) + Math.PI) / (2 * Math.PI) * bins) % bins;
            var share = chroma * chroma;
            weight[bin] += share; a[bin] += x * share; b[bin] += y * share; light[bin] += l * share;
        }
        // Neighbouring hues belong to the same visual colour; a peak split across a bin edge must still win.
        double Around(double[] values, int bin) => values[bin] + values[(bin + 1) % bins] + values[(bin + bins - 1) % bins];
        var best = Enumerable.Range(0, bins).MaxBy(bin => Around(weight, bin));
        var sum = Around(weight, best);
        if (sum / count < .00012) return new(totalLight / count, .008, 260);
        var (meanA, meanB) = (Around(a, best) / sum, Around(b, best) / sum);
        return new(Around(light, best) / sum, Math.Sqrt(meanA * meanA + meanB * meanB), Math.Atan2(meanB, meanA) * 180 / Math.PI);
    }

    private static SolidColorBrush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    private static (double L, double A, double B) Oklab(byte red, byte green, byte blue)
    {
        static double Linear(byte value) { var x = value / 255d; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
        double r = Linear(red), g = Linear(green), b = Linear(blue);
        var l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
        var m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
        var s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + .4505937099 * s,
            .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }

    /// <summary>Converts OKLCH to sRGB, reducing chroma until the colour is displayable so hue never shifts by clipping.</summary>
    internal static Color Oklch(double light, double chroma, double hue)
    {
        for (; ; chroma -= .005)
        {
            var angle = hue * Math.PI / 180;
            double a = Math.Max(0, chroma) * Math.Cos(angle), b = Math.Max(0, chroma) * Math.Sin(angle);
            var l = Math.Pow(light + .3963377774 * a + .2158037573 * b, 3);
            var m = Math.Pow(light - .1055613458 * a - .0638541728 * b, 3);
            var s = Math.Pow(light - .0894841775 * a - 1.2914855480 * b, 3);
            double red = 4.0767416621 * l - 3.3077115913 * m + .2309699292 * s,
                green = -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s,
                blue = -.0041960863 * l - .7034186147 * m + 1.7076147010 * s;
            static bool Inside(double value) => value is >= -.0005 and <= 1.0005;
            if (chroma > 0 && !(Inside(red) && Inside(green) && Inside(blue))) continue;
            static byte Encode(double value)
            {
                value = Math.Clamp(value, 0, 1);
                return (byte)Math.Round(255 * (value <= .0031308 ? 12.92 * value : 1.055 * Math.Pow(value, 1 / 2.4) - .055));
            }
            return Color.FromRgb(Encode(red), Encode(green), Encode(blue));
        }
    }
}
