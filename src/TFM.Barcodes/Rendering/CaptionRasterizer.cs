namespace TFM.Barcodes;

/// <summary>
/// Places caption glyphs for raster output, as runs along each row of the font. Both PNG paths draw
/// from this, so the caption lands in exactly the same place in each.
/// </summary>
internal sealed class CaptionRasterizer
{
    private readonly string _caption;
    private readonly int _width;
    private readonly int _left;

    public CaptionRasterizer(BarcodeLayout layout, string caption)
    {
        _caption = caption;
        _width = layout.Width;

        // Scale the 5x7 glyphs to whatever whole multiple fits the caption band, so the text stays
        // crisp - a fractional scale would blur it, and there is no anti-aliasing here to soften it.
        Scale = Math.Max(1, layout.CaptionFontSize / BitmapFont5x7.GlyphHeight);
        Top = layout.SymbolHeight + (Scale * 2);

        // A caption wider than the image starts at the left edge and is cut off at the right.
        _left = (int)Math.Max(0, (_width - (BitmapFont5x7.MeasureColumns(caption) * (long)Scale)) / 2);
    }

    /// <summary>Pixels per font pixel, both ways.</summary>
    public int Scale { get; }

    /// <summary>First pixel row of the text.</summary>
    public int Top { get; }

    /// <summary>
    /// Finds the next run of set pixels in one row of the font, moving <paramref name="column"/>,
    /// which starts at 0, past it.
    /// </summary>
    public bool NextRun(int fontRow, ref int column, out int x, out int width)
    {
        var columns = _caption.Length * BitmapFont5x7.Advance;
        while (column < columns && !IsSet(column, fontRow))
            column++;

        var start = column;
        while (column < columns && IsSet(column, fontRow))
            column++;

        var left = _left + ((long)start * Scale);
        x = (int)Math.Min(left, _width);
        width = (int)Math.Min((long)(column - start) * Scale, _width - x);
        return width > 0;
    }

    /// <summary>The same for a pixel row of the image, which may be above or below the text.</summary>
    public bool NextRunAt(int y, ref int column, out int x, out int width)
    {
        if (y >= Top && y < Top + (BitmapFont5x7.GlyphHeight * Scale))
            return NextRun((y - Top) / Scale, ref column, out x, out width);

        x = width = 0;
        return false;
    }

    private bool IsSet(int column, int fontRow)
    {
        var (index, glyphColumn) = Math.DivRem(column, BitmapFont5x7.Advance);
        return BitmapFont5x7.IsSet(_caption[index], glyphColumn, fontRow);
    }
}
