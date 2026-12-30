using System.Text;
using Net.Codecrete.QrCodeGenerator;
using QRCoder;
using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.QrCode.Internal;

namespace TFM.Barcodes.Benchmarks;

/// <summary>
/// One entry point per library and task, so the timings, the output sizes and the equivalence
/// checks all run exactly the same code.
/// </summary>
internal static class Workloads
{
    public const string Short = "TFM-12345";
    public const string Url = "https://example.test/products/12345?ref=label&batch=2026-12";
    public const string Code128Text = "GC-ABCDEF-20261231";
    public const string Ean13Digits = "5901234123457";
    public const int ModuleSize = 4;

    /// <summary>1,200 characters of mixed-case text, which every library encodes in byte mode.</summary>
    public static readonly string Large = BuildLarge();

    private static readonly BarcodeOptions MediumEcc = new() { QrErrorCorrection = QrErrorCorrection.M };
    private static readonly BarcodeRenderOptions Render = new() { ModuleSize = ModuleSize, IncludeCaption = false };

    private static string BuildLarge()
    {
        var text = new StringBuilder(1200);
        for (var i = 0; text.Length < 1200; i++)
            text.Append("Line ").Append(i).Append(": sample payload text; ");
        return text.ToString(0, 1200);
    }

    // ---- QR matrix -----------------------------------------------------------------------------

    public static BarcodePattern TfmQr(string text) => Barcode.Encode(text, BarcodeSymbology.Qr, MediumEcc);

    public static QRCodeData QrCoderQr(string text) =>
        QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M);

    // EncodeText would raise the error correction level when there is room, which is different work.
    public static QrCode CodecreteQr(string text) =>
        QrCode.EncodeTextAdvanced(text, QrCode.Ecc.Medium, false);

    public static ZXing.QrCode.Internal.QRCode ZxingQr(string text) => ZXing.QrCode.Internal.Encoder.encode(text, ErrorCorrectionLevel.M);

    // ---- linear modules ------------------------------------------------------------------------

    public static BarcodePattern TfmCode128() => Barcode.Encode(Code128Text, BarcodeSymbology.Code128);

    // Kept between calls, as an application would keep them, so that building them is not measured.
    private static readonly ZXing.OneD.Code128Writer ZxingCode128Writer = new();
    private static readonly ZXing.OneD.EAN13Writer ZxingEan13Writer = new();

    public static bool[] ZxingCode128() => ZxingCode128Writer.encode(Code128Text);

    public static BarcodePattern TfmEan13() => Barcode.Encode(Ean13Digits, BarcodeSymbology.Ean13);

    public static bool[] ZxingEan13() => ZxingEan13Writer.encode(Ean13Digits);

    // ---- value to finished image ---------------------------------------------------------------

    public static byte[] TfmQrPng() => BarcodePngWriter.Write(TfmQr(Url), Render);

    public static byte[] QrCoderQrPng()
    {
        using var data = QrCoderQr(Url);
        using var png = new PngByteQRCode(data);
        return png.GetGraphic(ModuleSize);
    }

    public static byte[] CodecreteQrPng() => CodecreteQr(Url).ToPngBitmap(border: 4, scale: ModuleSize);

    public static string TfmQrSvg() => BarcodeSvgWriter.Write(TfmQr(Url), Render);

    public static string QrCoderQrSvg()
    {
        using var data = QrCoderQr(Url);
        using var svg = new SvgQRCode(data);
        return svg.GetGraphic(ModuleSize);
    }

    public static string CodecreteQrSvg() => CodecreteQr(Url).ToSvgString(border: 4);

    public static byte[] TfmCode128Png() => BarcodePngWriter.Write(TfmCode128(), Render);

    public static byte[] BarcodeLibCode128Png()
    {
        // Same pixel size as the TFM image, two 10-module quiet zones included.
        var (width, height) = Code128ImageSize;
        using var barcode = new BarcodeStandard.Barcode { IncludeLabel = false };
        using var image = barcode.Encode(BarcodeStandard.Type.Code128, Code128Text,
            SKColors.Black, SKColors.White, width, height);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static string TfmCode128Svg() => BarcodeSvgWriter.Write(TfmCode128(), Render);

    private static readonly (int Width, int Height) Code128ImageSize = MeasureCode128();

    // After Code128ImageSize, because static fields are set in the order they are written.
    private static readonly BarcodeWriterSvg ZxingSvgWriter = new()
    {
        Format = BarcodeFormat.CODE_128,
        Options = new EncodingOptions
        {
            Width = Code128ImageSize.Width,
            Height = Code128ImageSize.Height,
            Margin = 10,
            PureBarcode = true,
        },
    };

    public static string ZxingCode128Svg() => ZxingSvgWriter.Write(Code128Text).Content;

    private static (int Width, int Height) MeasureCode128()
    {
        var pattern = TfmCode128();
        return ((pattern.ModuleCount + (pattern.QuietZoneModules * 2)) * ModuleSize, 140);
    }

    // ---- styled QR (no equivalent output elsewhere, so before and after only) --------------------

    private static readonly byte[] Logo = BarcodePngWriter.Write(TfmQr("LOGO"), new BarcodeRenderOptions
    {
        ModuleSize = 8,
        Foreground = "#663399",
        QrStyle = new QrStyleOptions { ModuleShape = QrModuleShape.Rounded },
    });

    private static readonly BarcodePattern StyledSource = Barcode.Encode(Url, BarcodeSymbology.Qr,
        new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });

    public static BarcodeRenderOptions Styled(QrModuleShape shape, bool decorated) => new()
    {
        ModuleSize = 8,
        IncludeCaption = false,
        QrStyle = new QrStyleOptions
        {
            ModuleShape = shape,
            EyeFrameShape = QrEyeShape.Rounded,
            EyeBallShape = QrEyeShape.Circle,
            Gradient = decorated ? new QrGradient { StartColor = "#000000", EndColor = "#1A1A6E", AngleDegrees = 45 } : null,
            Logo = decorated ? new QrLogo { Png = Logo } : null,
        },
    };

    public static byte[] StyledPng(BarcodeRenderOptions options) => BarcodePngWriter.Write(StyledSource, options);

    public static string StyledSvg(BarcodeRenderOptions options) => BarcodeSvgWriter.Write(StyledSource, options);
}
