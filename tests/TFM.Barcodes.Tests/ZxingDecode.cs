using ZXing;
using ZXing.Common;

namespace TFM.Barcodes.Tests;

/// <summary>
/// Decodes a rendered PNG with ZXing.Net, an independent third-party reader.
/// </summary>
/// <remarks>
/// This closes the one loop the in-repo decoders cannot: their width tables are transcriptions of
/// the same published tables the encoders use, so a consistent transcription error would round-trip
/// cleanly through both. ZXing's tables are somebody else's transcription entirely. The full
/// pipeline is exercised - encode, PNG writer, pixel decode, ZXing - so this also proves the
/// rendered image is what a real reader expects, not just the module string.
/// </remarks>
internal static class ZxingDecode
{
    /// <summary>Renders the pattern to PNG, reads the pixels back and decodes them with ZXing.</summary>
    public static Result DecodePattern(BarcodePattern pattern, BarcodeFormat format,
        Action<DecodingOptions>? configure = null)
    {
        // Captions off: the bitmap-font band under EAN, UPC and ITF-14 symbols is extra ink the
        // binarizer has to ignore, and caption rendering is already covered by WriterTests.
        // Four pixels per module keeps ZXing comfortably clear of its run-quantisation limits.
        var png = BarcodePngWriter.Write(pattern, new BarcodeRenderOptions
        {
            ModuleSize = 4,
            IncludeCaption = false,
        });

        var pixels = PngReader.ReadPixels(png);

        // One luminance byte per pixel: dark bar = 0, background = 255.
        var luminance = new byte[pixels.Width * pixels.Height];
        for (var y = 0; y < pixels.Height; y++)
        {
            var rowStart = y * pixels.Width;
            for (var x = 0; x < pixels.Width; x++)
                luminance[rowStart + x] = pixels[x, y] ? (byte)0 : (byte)255;
        }

        var source = new RGBLuminanceSource(luminance, pixels.Width, pixels.Height,
            RGBLuminanceSource.BitmapFormat.Gray8);

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,
            Options =
            {
                TryHarder = true,
                PossibleFormats = [format],
            },
        };
        configure?.Invoke(reader.Options);

        var result = reader.Decode(source);

        Assert.NotNull(result);
        Assert.Equal(format, result.BarcodeFormat);
        return result;
    }

    /// <summary>
    /// Renders a styled QR to truecolor PNG, converts to luminance and decodes with ZXing. This is
    /// the scannability proof for every styled mode: if ZXing cannot read it, the styling went too
    /// far.
    /// </summary>
    public static Result DecodeStyledQr(BarcodePattern pattern, QrStyleOptions style, int moduleSize = 4)
    {
        var png = BarcodePngWriter.Write(pattern, new BarcodeRenderOptions
        {
            ModuleSize = moduleSize,
            IncludeCaption = false,
            QrStyle = style,
        });

        var pixels = PngReader.ReadRgba(png);

        // Composite over white first - transparent backgrounds must not read as dark - then the
        // usual integer luma weights.
        var luminance = new byte[pixels.Width * pixels.Height];
        for (var y = 0; y < pixels.Height; y++)
        {
            var rowStart = y * pixels.Width;
            for (var x = 0; x < pixels.Width; x++)
            {
                var (r, g, b, a) = pixels[x, y];
                var red = ((r * a) + (255 * (255 - a))) / 255;
                var green = ((g * a) + (255 * (255 - a))) / 255;
                var blue = ((b * a) + (255 * (255 - a))) / 255;
                luminance[rowStart + x] = (byte)(((299 * red) + (587 * green) + (114 * blue)) / 1000);
            }
        }

        var source = new RGBLuminanceSource(luminance, pixels.Width, pixels.Height,
            RGBLuminanceSource.BitmapFormat.Gray8);

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,
            Options =
            {
                TryHarder = true,
                PossibleFormats = [BarcodeFormat.QR_CODE],
            },
        };

        var result = reader.Decode(source);

        Assert.NotNull(result);
        Assert.Equal(BarcodeFormat.QR_CODE, result.BarcodeFormat);
        return result;
    }
}
