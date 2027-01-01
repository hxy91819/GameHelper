using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameHelper.Desktop;

/// <summary>Turns square key art into a 2:3 poster without cropping it. Works on any thread.</summary>
internal static class PosterComposer
{
    private const int Width = 800;
    private const int BlurColumns = 8;
    private const int BlurRows = 12;

    /// <summary>Returns portrait art unchanged, composes wider art, and returns null when the image is unusable.</summary>
    public static byte[]? ToPoster(byte[] bytes)
    {
        if (!LocalGameArtwork.IsValidPoster(bytes)) return null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            if (frame.PixelWidth <= frame.PixelHeight * .76) return bytes;
            var scale = (double)Math.Min(Width, frame.PixelWidth) / frame.PixelWidth;
            var art = new FormatConvertedBitmap(new TransformedBitmap(frame, new ScaleTransform(scale, scale)), PixelFormats.Bgr32, null, 0);
            int width = art.PixelWidth, artHeight = art.PixelHeight, height = width * 3 / 2, stride = width * 4;
            var source = new byte[stride * artHeight];
            art.CopyPixels(source, stride, 0);
            var output = Backdrop(source, width, artHeight, height);
            Buffer.BlockCopy(source, 0, output, (height - artHeight) / 2 * stride, source.Length);
            var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, output, stride)));
            using var result = new MemoryStream();
            encoder.Save(result);
            return result.ToArray();
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or FileFormatException or IOException or COMException or OverflowException) { return null; }
    }

    // Averaging a centre crop into a tiny grid and interpolating it back is a cheap, smooth blur.
    private static byte[] Backdrop(byte[] source, int width, int artHeight, int height)
    {
        var cropWidth = Math.Min(width, artHeight * 2 / 3);
        var left = (width - cropWidth) / 2;
        var grid = new double[BlurRows, BlurColumns, 3];
        for (var row = 0; row < BlurRows; row++) for (var column = 0; column < BlurColumns; column++)
        {
            int top = row * artHeight / BlurRows, bottom = (row + 1) * artHeight / BlurRows;
            int start = left + column * cropWidth / BlurColumns, end = left + (column + 1) * cropWidth / BlurColumns;
            for (var channel = 0; channel < 3; channel++)
            {
                long sum = 0;
                for (var y = top; y < bottom; y++) for (var x = start; x < end; x++) sum += source[(y * width + x) * 4 + channel];
                // Slightly darker than the art, so the seam reads as a backdrop.
                grid[row, column, channel] = sum * .6 / Math.Max(1, (bottom - top) * (end - start));
            }
        }
        var output = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var (row, nextRow, rowPart) = Sample(y, height, BlurRows);
            for (var x = 0; x < width; x++)
            {
                var (column, nextColumn, columnPart) = Sample(x, width, BlurColumns);
                for (var channel = 0; channel < 3; channel++)
                {
                    var upper = grid[row, column, channel] * (1 - columnPart) + grid[row, nextColumn, channel] * columnPart;
                    var lower = grid[nextRow, column, channel] * (1 - columnPart) + grid[nextRow, nextColumn, channel] * columnPart;
                    output[(y * width + x) * 4 + channel] = (byte)(upper * (1 - rowPart) + lower * rowPart);
                }
            }
        }
        return output;
    }

    private static (int Index, int Next, double Part) Sample(int position, int length, int cells)
    {
        var at = Math.Clamp((position + .5) * cells / length - .5, 0, cells - 1);
        var index = (int)at;
        return (index, Math.Min(index + 1, cells - 1), at - index);
    }
}
