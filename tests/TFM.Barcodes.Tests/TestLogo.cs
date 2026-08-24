namespace TFM.Barcodes.Tests;

/// <summary>
/// A real 8-bit truecolor PNG fixture for logo tests, produced by the library's own styled writer
/// so no binary blob needs to live in the repository.
/// </summary>
internal static class TestLogo
{
    private static readonly Lazy<byte[]> Cached = new(() =>
    {
        var pattern = Barcode.Encode("L", BarcodeSymbology.Qr);
        return BarcodePngWriter.Write(pattern, new BarcodeRenderOptions
        {
            ModuleSize = 2,
            IncludeCaption = false,
            Foreground = "#663399",
            QrStyle = new QrStyleOptions { ModuleShape = QrModuleShape.Rounded },
        });
    });

    public static byte[] Png() => Cached.Value;
}
