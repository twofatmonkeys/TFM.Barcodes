using System.Buffers.Binary;
using System.Text;

namespace TFM.Barcodes.Benchmarks;

/// <summary>Refuses to compare timings for symbols of different sizes.</summary>
internal static class EquivalenceCheck
{
    public static void SameQrVersion(string text)
    {
        var tfm = Workloads.TfmQr(text).ModuleCount;

        // QRCoder's matrix includes the four-module quiet zone on each side.
        var qrCoder = Workloads.QrCoderQr(text).ModuleMatrix.Count - 8;
        var codecrete = Workloads.CodecreteQr(text).Size;
        var zxing = Workloads.ZxingQr(text).Matrix.Width;

        if (qrCoder != tfm || codecrete != tfm || zxing != tfm)
            throw new InvalidOperationException(
                $"The libraries chose different sizes: TFM {tfm}, QRCoder {qrCoder}, Codecrete {codecrete}, ZXing {zxing}.");
    }
}

/// <summary>Prints the size of each finished image, for the table in docs/benchmarks.md.</summary>
internal static class OutputSizes
{
    public static void Print()
    {
        Png("QR PNG", "TFM", Workloads.TfmQrPng());
        Png("QR PNG", "QRCoder", Workloads.QrCoderQrPng());
        Png("QR PNG", "Codecrete", Workloads.CodecreteQrPng());
        Svg("QR SVG", "TFM", Workloads.TfmQrSvg());
        Svg("QR SVG", "QRCoder", Workloads.QrCoderQrSvg());
        Svg("QR SVG", "Codecrete", Workloads.CodecreteQrSvg());
        Png("Code 128 PNG", "TFM", Workloads.TfmCode128Png());
        Png("Code 128 PNG", "BarcodeLib", Workloads.BarcodeLibCode128Png());
        Svg("Code 128 SVG", "TFM", Workloads.TfmCode128Svg());
        Svg("Code 128 SVG", "ZXing", Workloads.ZxingCode128Svg());
        Png("Styled PNG (dot)", "TFM", Workloads.StyledPng(Workloads.Styled(QrModuleShape.Dot, false)));
        Png("Styled PNG (gradient, logo)", "TFM", Workloads.StyledPng(Workloads.Styled(QrModuleShape.Connected, true)));
        foreach (var (name, text) in new[] { ("Short", Workloads.Short), ("Url", Workloads.Url), ("Large", Workloads.Large) })
        {
            EquivalenceCheck.SameQrVersion(text);
            Console.WriteLine($"{name}: {text.Length} characters, {Workloads.TfmQr(text).ModuleCount} modules square in all four libraries");
        }
    }

    private static void Png(string task, string library, byte[] png) => Console.WriteLine(
        $"{task} | {library} | {png.Length:N0} bytes | {BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16))}x{BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20))}");

    private static void Svg(string task, string library, string svg) =>
        Console.WriteLine($"{task} | {library} | {Encoding.UTF8.GetByteCount(svg):N0} bytes");
}
