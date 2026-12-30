namespace TFM.Barcodes;

/// <summary>
/// How a <see cref="BarcodePattern"/> should be drawn. The defaults produce a symbol that scans at
/// normal print and screen sizes.
/// </summary>
public sealed class BarcodeRenderOptions
{
    /// <summary>
    /// Device units per module - pixels for PNG, user units for SVG. For a linear symbology this
    /// is the X-dimension, and it is the single most important number for scanning: below about
    /// two pixels per module a screen reader starts to struggle.
    /// </summary>
    public int ModuleSize { get; init; } = 3;

    /// <summary>
    /// Height of the bars, in device units, for linear symbologies. Ignored for matrix symbols,
    /// which are always square. Excludes the caption band and any bearer bars.
    /// </summary>
    public int BarHeight { get; init; } = 60;

    /// <summary>
    /// Whether the symbology's quiet zone is drawn. Leave this on unless the surrounding layout
    /// already guarantees clear space - a symbol butted against other content will not scan.
    /// </summary>
    public bool IncludeQuietZone { get; init; } = true;

    /// <summary>
    /// Whether the pattern's caption is drawn beneath the symbol. Only has an effect when the
    /// pattern actually carries one.
    /// </summary>
    public bool IncludeCaption { get; init; } = true;

    /// <summary>
    /// Whether ITF-14 is drawn with bearer bars: a bar two modules thick above and below the symbol,
    /// which stops a scan line that drifts off the top or bottom from reading a shorter number. GS1
    /// requires them wherever they can be printed. Makes the image four modules taller. Ignored for
    /// every other symbology.
    /// </summary>
    public bool IncludeBearerBars { get; init; } = true;

    /// <summary>Bar colour, as "#RRGGBB" or "#RGB", with or without the "#". Dark on light is what scanners expect.</summary>
    public string Foreground { get; init; } = "#000000";

    /// <summary>
    /// Background colour in the same form as <see cref="Foreground"/>, or null for no background at all (a transparent PNG,
    /// or an SVG with no backing rectangle).
    /// </summary>
    public string? Background { get; init; } = "#FFFFFF";

    /// <summary>
    /// QR-only styling - module shapes, eye styling, gradients and a centre logo. Null, the
    /// default, renders the classic square-module symbol. Ignored for linear symbologies, the
    /// same way <see cref="BarHeight"/> is ignored for matrix ones.
    /// </summary>
    public QrStyleOptions? QrStyle { get; init; }

    internal static readonly BarcodeRenderOptions Default = new();

    internal void Validate()
    {
        if (ModuleSize < 1)
            throw new ArgumentOutOfRangeException(nameof(ModuleSize), ModuleSize,
                "Module size must be at least 1 device unit.");

        if (BarHeight < 1)
            throw new ArgumentOutOfRangeException(nameof(BarHeight), BarHeight,
                "Bar height must be at least 1 device unit.");

        HexColor.Parse(Foreground, nameof(Foreground));
        if (Background is not null)
            HexColor.Parse(Background, nameof(Background));

        QrStyle?.Validate();
    }
}
