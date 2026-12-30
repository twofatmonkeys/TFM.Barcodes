namespace TFM.Barcodes;

/// <summary>
/// Turns a pattern plus render options into device-unit geometry. Shared by the SVG and PNG
/// writers so the two produce the same picture rather than drifting apart.
/// </summary>
internal sealed class BarcodeLayout
{
    /// <summary>GS1's minimum thickness for a bearer bar, in modules.</summary>
    private const int BearerBarModules = 2;

    /// <exception cref="ArgumentOutOfRangeException">The image would be too large to describe.</exception>
    public BarcodeLayout(BarcodePattern pattern, BarcodeRenderOptions options)
    {
        var quietZone = options.IncludeQuietZone ? pattern.QuietZoneModules : 0;
        long module = options.ModuleSize;
        var width = (pattern.ModuleCount + (quietZone * 2L)) * module;
        ThrowIfTooLarge(width, nameof(options.ModuleSize), options.ModuleSize);

        // A symbol is at least three modules wide, so nothing below overflows now the width has fitted.
        Width = (int)width;
        Module = options.ModuleSize;
        QuietZone = quietZone * Module;
        BearerBarHeight = options.IncludeBearerBars && pattern.Symbology == BarcodeSymbology.Itf14
            ? BearerBarModules * Module
            : 0;
        BarsTop = QuietZone + BearerBarHeight;
        RowHeight = pattern.IsMatrix ? Module : options.BarHeight;

        var symbolHeight = (BarsTop * 2L) + ((long)RowHeight * pattern.RowCount);

        // The caption band is proportional to the module size so it scales with the symbol.
        HasCaption = options.IncludeCaption && !string.IsNullOrEmpty(pattern.Caption);
        CaptionFontSize = HasCaption ? Math.Max(Module * 3, 8) : 0;
        var height = symbolHeight + CaptionFontSize + (CaptionFontSize / 2);
        ThrowIfTooLarge(height, nameof(options.BarHeight), options.BarHeight);

        SymbolHeight = (int)symbolHeight;
        Height = (int)height;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Height of the symbol itself, quiet zone included, caption excluded.</summary>
    public int SymbolHeight { get; }

    /// <summary>Device units per module.</summary>
    public int Module { get; }

    /// <summary>Thickness of the quiet zone, in device units. Also where the first module starts.</summary>
    public int QuietZone { get; }

    /// <summary>
    /// Thickness of the bearer bars, or 0 for none. One sits directly above the bars and one directly
    /// below, each the full width of the image.
    /// </summary>
    public int BearerBarHeight { get; }

    /// <summary>Where the first row of modules starts.</summary>
    public int BarsTop { get; }

    /// <summary>Height of one row of modules: the bars of a linear symbol, or one module of a matrix.</summary>
    public int RowHeight { get; }

    public bool HasCaption { get; }

    public int CaptionFontSize { get; }

    /// <summary>Just under the symbol, leaving room for descenders below it.</summary>
    public int CaptionBaseline => SymbolHeight + CaptionFontSize;

    private static void ThrowIfTooLarge(long length, string paramName, int value)
    {
        if (length > int.MaxValue)
            throw new ArgumentOutOfRangeException(paramName, value,
                $"The image would be {length} units across, which is too large to draw.");
    }
}
