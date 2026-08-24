namespace TFM.Barcodes;

/// <summary>
/// Renders a pattern as a PNG.
/// </summary>
/// <remarks>
/// <para>
/// Written by hand rather than through an imaging library, which keeps this package free of
/// dependencies. A barcode is two colours, so the output is a 1-bit paletted PNG - the smallest
/// legal encoding, and a natural fit for the data.
/// </para>
/// <para>
/// For print, prefer <see cref="BarcodeSvgWriter"/>. A raster barcode is locked to the resolution
/// it was generated at, and resampling it is what makes bars uneven and scanners fail.
/// </para>
/// </remarks>
public static class BarcodePngWriter
{
    /// <summary>Renders the pattern as PNG bytes.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    public static byte[] Write(BarcodePattern pattern, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var o = options ?? BarcodeRenderOptions.Default;
        o.Validate();

        if (o.QrStyle is { IsDefaultLook: false } && pattern.Symbology == BarcodeSymbology.Qr)
        {
            var (rgba, styledWidth, styledHeight) = QrStyleRasterizer.Render(pattern, o);
            return EncodeTruecolor(rgba, styledWidth, styledHeight, opaque: o.Background is not null);
        }

        var layout = new BarcodeLayout(pattern, o);
        var canvas = Rasterise(pattern, o, layout);

        return Encode(canvas, layout.Width, layout.Height, o);
    }

    /// <summary>One bit per pixel: true where the foreground colour goes.</summary>
    private static bool[] Rasterise(BarcodePattern pattern, BarcodeRenderOptions o, BarcodeLayout layout)
    {
        var canvas = new bool[layout.Width * layout.Height];

        foreach (var run in layout.DarkRuns())
        {
            for (var y = run.Y; y < run.Y + run.Height && y < layout.Height; y++)
            {
                var rowStart = y * layout.Width;
                for (var x = run.X; x < run.X + run.Width && x < layout.Width; x++)
                    canvas[rowStart + x] = true;
            }
        }

        if (layout.HasCaption)
            DrawCaption(canvas, layout, pattern.Caption!);

        return canvas;
    }

    private static void DrawCaption(bool[] canvas, BarcodeLayout layout, string caption) =>
        CaptionRasterizer.Draw(layout, caption, (x, y, size) => Fill(canvas, layout, x, y, size));

    private static void Fill(bool[] canvas, BarcodeLayout layout, int x, int y, int size)
    {
        for (var dy = 0; dy < size; dy++)
        {
            var py = y + dy;
            if (py < 0 || py >= layout.Height)
                continue;

            for (var dx = 0; dx < size; dx++)
            {
                var px = x + dx;
                if (px >= 0 && px < layout.Width)
                    canvas[(py * layout.Width) + px] = true;
            }
        }
    }

    // ---- PNG encoding --------------------------------------------------------------------------

    /// <summary>
    /// Encodes a straight-alpha RGBA canvas as 8-bit truecolor - colour type 2 when the
    /// background is opaque (every alpha is 255 by construction, so the channel is dropped) and
    /// colour type 6 when the background is transparent. Styled symbols land here; the classic
    /// two-colour path stays 1-bit.
    /// </summary>
    private static byte[] EncodeTruecolor(byte[] rgba, int width, int height, bool opaque)
    {
        using var output = new MemoryStream();
        output.Write(PngPrimitives.Signature);

        PngPrimitives.WriteChunk(output, "IHDR", ihdr =>
        {
            PngPrimitives.WriteInt(ihdr, width);
            PngPrimitives.WriteInt(ihdr, height);
            ihdr.WriteByte(8);                       // bit depth
            ihdr.WriteByte(opaque ? (byte)2 : (byte)6);  // colour type: RGB or RGBA
            ihdr.WriteByte(0);                       // compression: deflate
            ihdr.WriteByte(0);                       // filter: adaptive
            ihdr.WriteByte(0);                       // interlace: none
        });

        var channels = opaque ? 3 : 4;
        var raw = new byte[((width * channels) + 1) * height];

        for (var y = 0; y < height; y++)
        {
            var line = (y * ((width * channels) + 1)) + 1;   // byte after the filter byte
            for (var x = 0; x < width; x++)
            {
                var s = ((y * width) + x) * 4;
                var d = line + (x * channels);
                raw[d] = rgba[s];
                raw[d + 1] = rgba[s + 1];
                raw[d + 2] = rgba[s + 2];
                if (!opaque)
                    raw[d + 3] = rgba[s + 3];
            }
        }

        PngPrimitives.WriteChunk(output, "IDAT", idat => idat.Write(PngPrimitives.Deflate(raw)));
        PngPrimitives.WriteChunk(output, "IEND", _ => { });

        return output.ToArray();
    }

    private static byte[] Encode(bool[] canvas, int width, int height, BarcodeRenderOptions o)
    {
        using var output = new MemoryStream();
        output.Write(PngPrimitives.Signature);

        // Bit depth 1, colour type 3 (palette): two colours is all a barcode has.
        PngPrimitives.WriteChunk(output, "IHDR", ihdr =>
        {
            PngPrimitives.WriteInt(ihdr, width);
            PngPrimitives.WriteInt(ihdr, height);
            ihdr.WriteByte(1);   // bit depth
            ihdr.WriteByte(3);   // colour type: indexed
            ihdr.WriteByte(0);   // compression: deflate
            ihdr.WriteByte(0);   // filter: adaptive
            ihdr.WriteByte(0);   // interlace: none
        });

        var background = ParseColour(o.Background ?? "#FFFFFF");
        var foreground = ParseColour(o.Foreground);

        PngPrimitives.WriteChunk(output, "PLTE", plte =>
        {
            plte.Write(background);
            plte.Write(foreground);
        });

        if (o.Background is null)
        {
            // tRNS entries run in palette order, so one byte makes index 0 transparent and leaves
            // index 1 - the bars - fully opaque.
            PngPrimitives.WriteChunk(output, "tRNS", trns => trns.WriteByte(0));
        }

        PngPrimitives.WriteChunk(output, "IDAT",
            idat => idat.Write(PngPrimitives.Deflate(PackScanlines(canvas, width, height))));
        PngPrimitives.WriteChunk(output, "IEND", _ => { });

        return output.ToArray();
    }

    /// <summary>Packs the canvas into 1-bit scanlines, each prefixed with its filter byte.</summary>
    private static byte[] PackScanlines(bool[] canvas, int width, int height)
    {
        var stride = (width + 7) / 8;
        var raw = new byte[(stride + 1) * height];

        for (var y = 0; y < height; y++)
        {
            var lineStart = y * (stride + 1);
            raw[lineStart] = 0;   // filter type 0 (none): the data is already tiny once deflated

            var rowStart = y * width;
            for (var x = 0; x < width; x++)
            {
                if (!canvas[rowStart + x])
                    continue;

                // Pixels pack most-significant-bit first within each byte.
                raw[lineStart + 1 + (x / 8)] |= (byte)(0x80 >> (x % 8));
            }
        }

        return raw;
    }

    private static byte[] ParseColour(string value)
    {
        var (r, g, b) = HexColor.Parse(value);
        return [r, g, b];
    }
}
