using BenchmarkDotNet.Attributes;

namespace TFM.Barcodes.Benchmarks;

/// <summary>Text to QR module matrix at error correction M, automatic version and mask.</summary>
public class QrEncodeBenchmarks
{
    [Params("Short", "Url", "Large")]
    public string Content { get; set; } = "";

    private string _text = "";

    [GlobalSetup]
    public void Setup()
    {
        _text = Content switch
        {
            "Short" => Workloads.Short,
            "Url" => Workloads.Url,
            _ => Workloads.Large,
        };
        EquivalenceCheck.SameQrVersion(_text);
    }

    [Benchmark(Baseline = true)] public object Tfm() => Workloads.TfmQr(_text);
    [Benchmark] public object QRCoder() => Workloads.QrCoderQr(_text);
    [Benchmark] public object Codecrete() => Workloads.CodecreteQr(_text);
    [Benchmark] public object ZXing() => Workloads.ZxingQr(_text);
}

/// <summary>Text to linear modules.</summary>
[GroupBenchmarksBy(BenchmarkDotNet.Configs.BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class LinearEncodeBenchmarks
{
    [BenchmarkCategory("Code128"), Benchmark(Baseline = true)] public object TfmCode128() => Workloads.TfmCode128();
    [BenchmarkCategory("Code128"), Benchmark] public object ZXingCode128() => Workloads.ZxingCode128();
    [BenchmarkCategory("Ean13"), Benchmark(Baseline = true)] public object TfmEan13() => Workloads.TfmEan13();
    [BenchmarkCategory("Ean13"), Benchmark] public object ZXingEan13() => Workloads.ZxingEan13();
}

/// <summary>Text to a finished image, encoding included.</summary>
[GroupBenchmarksBy(BenchmarkDotNet.Configs.BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class ImageBenchmarks
{
    [BenchmarkCategory("QrPng"), Benchmark(Baseline = true)] public object TfmQrPng() => Workloads.TfmQrPng();
    [BenchmarkCategory("QrPng"), Benchmark] public object QRCoderQrPng() => Workloads.QrCoderQrPng();
    [BenchmarkCategory("QrPng"), Benchmark] public object CodecreteQrPng() => Workloads.CodecreteQrPng();
    [BenchmarkCategory("QrSvg"), Benchmark(Baseline = true)] public object TfmQrSvg() => Workloads.TfmQrSvg();
    [BenchmarkCategory("QrSvg"), Benchmark] public object QRCoderQrSvg() => Workloads.QrCoderQrSvg();
    [BenchmarkCategory("QrSvg"), Benchmark] public object CodecreteQrSvg() => Workloads.CodecreteQrSvg();
    [BenchmarkCategory("Code128Png"), Benchmark(Baseline = true)] public object TfmCode128Png() => Workloads.TfmCode128Png();
    [BenchmarkCategory("Code128Png"), Benchmark] public object BarcodeLibCode128Png() => Workloads.BarcodeLibCode128Png();
    [BenchmarkCategory("Code128Svg"), Benchmark(Baseline = true)] public object TfmCode128Svg() => Workloads.TfmCode128Svg();
    [BenchmarkCategory("Code128Svg"), Benchmark] public object ZXingCode128Svg() => Workloads.ZxingCode128Svg();
}

/// <summary>Styled QR output at 8 pixels per module. TFM only.</summary>
public class StyledQrBenchmarks
{
    private readonly BarcodeRenderOptions _dot = Workloads.Styled(QrModuleShape.Dot, decorated: false);
    private readonly BarcodeRenderOptions _connected = Workloads.Styled(QrModuleShape.Connected, decorated: false);
    private readonly BarcodeRenderOptions _decorated = Workloads.Styled(QrModuleShape.Connected, decorated: true);

    [Benchmark] public object DotPng() => Workloads.StyledPng(_dot);
    [Benchmark] public object ConnectedPng() => Workloads.StyledPng(_connected);
    [Benchmark] public object GradientAndLogoPng() => Workloads.StyledPng(_decorated);
    [Benchmark] public object ConnectedSvg() => Workloads.StyledSvg(_connected);
}
