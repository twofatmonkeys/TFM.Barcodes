namespace TFM.Barcodes;

/// <summary>
/// Places caption glyphs for raster output. The caller supplies the plotting - the 1-bit path
/// sets bits, the truecolor path sets pixels - so both draw the caption in exactly the same place.
/// </summary>
internal static class CaptionRasterizer
{
    /// <summary>
    /// Calls <paramref name="fill"/> with (x, y, size) for every scaled glyph block of the
    /// caption. Coordinates may fall outside the canvas; the plotter clips.
    /// </summary>
    public static void Draw(BarcodeLayout layout, string caption, Action<int, int, int> fill)
    {
        // Scale the 5x7 glyphs to whatever whole multiple fits the caption band, so the text stays
        // crisp - a fractional scale would blur it, and there is no anti-aliasing here to soften it.
        var scale = Math.Max(1, layout.CaptionFontSize / BitmapFont5x7.GlyphHeight);

        var textWidth = BitmapFont5x7.MeasureColumns(caption) * scale;
        var originX = (layout.Width - textWidth) / 2;
        var originY = layout.SymbolHeight + (scale * 2);

        if (originX < 0)
            originX = 0;

        for (var i = 0; i < caption.Length; i++)
        {
            var glyphX = originX + (i * BitmapFont5x7.Advance * scale);

            for (var column = 0; column < BitmapFont5x7.GlyphWidth; column++)
            {
                for (var row = 0; row < BitmapFont5x7.GlyphHeight; row++)
                {
                    if (!BitmapFont5x7.IsSet(caption[i], column, row))
                        continue;

                    fill(glyphX + (column * scale), originY + (row * scale), scale);
                }
            }
        }
    }
}
