namespace TFM.Barcodes;

/// <summary>
/// Turns a pattern plus render options into device-unit geometry. Shared by the SVG and PNG
/// writers so the two produce the same picture rather than drifting apart.
/// </summary>
internal sealed class BarcodeLayout
{
    private readonly BarcodePattern _pattern;
    private readonly BarcodeRenderOptions _options;
    private readonly int _quietZone;

    public BarcodeLayout(BarcodePattern pattern, BarcodeRenderOptions options)
    {
        _pattern = pattern;
        _options = options;
        _quietZone = options.IncludeQuietZone ? pattern.QuietZoneModules : 0;

        var module = options.ModuleSize;

        Width = (pattern.ModuleCount + (_quietZone * 2)) * module;

        HasCaption = options.IncludeCaption && !string.IsNullOrEmpty(pattern.Caption);

        // The caption band is proportional to the module size so it scales with the symbol.
        CaptionFontSize = HasCaption ? Math.Max(module * 3, 8) : 0;
        var captionBand = HasCaption ? CaptionFontSize + (CaptionFontSize / 2) : 0;

        SymbolHeight = pattern.IsMatrix
            ? (pattern.RowCount + (_quietZone * 2)) * module
            : (_quietZone * module * 2) + options.BarHeight;

        Height = SymbolHeight + captionBand;

        // Sit the baseline just under the symbol, leaving room for descenders below it.
        CaptionBaseline = SymbolHeight + CaptionFontSize;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Height of the symbol itself, quiet zone included, caption excluded.</summary>
    public int SymbolHeight { get; }

    public bool HasCaption { get; }

    public int CaptionFontSize { get; }

    public int CaptionBaseline { get; }

    /// <summary>
    /// The dark rectangles, merging horizontally adjacent modules into single runs. A linear
    /// symbology yields one run per bar; a matrix yields one per horizontal dark run per row.
    /// </summary>
    public IEnumerable<DarkRun> DarkRuns()
    {
        var module = _options.ModuleSize;
        var offset = _quietZone * module;

        for (var row = 0; row < _pattern.RowCount; row++)
        {
            var y = _pattern.IsMatrix ? offset + (row * module) : offset;
            var height = _pattern.IsMatrix ? module : _options.BarHeight;

            var column = 0;
            while (column < _pattern.ModuleCount)
            {
                if (!_pattern[column, row])
                {
                    column++;
                    continue;
                }

                var run = 1;
                while (column + run < _pattern.ModuleCount && _pattern[column + run, row])
                    run++;

                yield return new DarkRun(
                    offset + (column * module), y, run * module, height);

                column += run;
            }
        }
    }

    internal readonly record struct DarkRun(int X, int Y, int Width, int Height);
}
