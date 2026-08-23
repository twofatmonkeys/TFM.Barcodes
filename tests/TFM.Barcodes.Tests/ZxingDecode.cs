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
}
