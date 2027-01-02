using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHelper.Desktop;

/// <summary>Small luminance map of a poster: decides how dark the veil behind spine lettering must be.</summary>
internal sealed class SpineArt
{
    internal const int Columns = 48, Rows = 72;
    private readonly double[] _light = new double[Columns * Rows];

    /// <summary>Even dark art is calmed this much, so its own logos never compete with the title.</summary>
    private const double Lightest = .62;

    private SpineArt() { }

    internal static SpineArt? FromPoster(ImageSource? poster)
    {
        if (poster is not BitmapSource { IsFrozen: true, PixelWidth: > 0, PixelHeight: > 0 } source) return null;
        var small = new TransformedBitmap(source, new ScaleTransform((double)Columns / source.PixelWidth, (double)Rows / source.PixelHeight));
        var pixels = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0);
        int width = pixels.PixelWidth, height = pixels.PixelHeight;
        var data = new byte[width * 4 * height];
        pixels.CopyPixels(data, width * 4, 0);
        var art = new SpineArt();
        for (var row = 0; row < Rows; row++)
            for (var column = 0; column < Columns; column++)
            {
                var at = (Math.Min(row, height - 1) * width + Math.Min(column, width - 1)) * 4;
                art._light[row * Columns + column] = Luminance(data[at + 2], data[at + 1], data[at]);
            }
        return art;
    }

    /// <summary>Veil opacity that keeps near-white lettering at 4.5:1 over the brightest part of the centred strip below <paramref name="top"/>.</summary>
    internal double VeilFor(double share, double top, Color veil)
    {
        var left = (1 - share) / 2;
        int from = Math.Clamp((int)(left * Columns), 0, Columns - 1), to = Math.Clamp((int)Math.Ceiling((left + share) * Columns), from + 1, Columns);
        double brightest = 0;
        for (var row = Math.Clamp((int)(top * Rows), 0, Rows - 1); row < Rows; row++)
            for (var column = from; column < to; column++) brightest = Math.Max(brightest, _light[row * Columns + column]);
        return VeilFor(brightest, veil);
    }

    internal static double VeilFor(double brightest, Color veil)
    {
        // Blending happens in gamma space; treating the art as a grey of equal luminance is accurate enough with the margin below.
        const double limit = .11;
        double art = Gamma(brightest), ground = Gamma(Luminance(veil.R, veil.G, veil.B)), target = Gamma(limit);
        return art <= target ? Lightest : Math.Clamp((art - target) / Math.Max(.01, art - ground), Lightest, .96);
    }

    internal static double Luminance(byte red, byte green, byte blue)
    {
        static double Linear(byte value) { var x = value / 255d; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); }
        return .2126 * Linear(red) + .7152 * Linear(green) + .0722 * Linear(blue);
    }

    private static double Gamma(double value) => value <= .0031308 ? 12.92 * value : 1.055 * Math.Pow(value, 1 / 2.4) - .055;
}
