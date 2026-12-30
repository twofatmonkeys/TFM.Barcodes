using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace TFM.Barcodes;

/// <summary>
/// Renders a pattern as a PNG.
/// </summary>
/// <remarks>
/// <para>
/// Written by hand rather than through an imaging library, which keeps this package free of
/// dependencies. A barcode is two colours, so the output is a 1-bit paletted PNG - the smallest
/// legal encoding, and a natural fit for the data. A styled QR symbol needs more, for its smooth
/// edges: an 8-bit palette, or full colour when it has a gradient or a logo.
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
    /// <exception cref="ArgumentException">An option is out of range or not a valid colour.</exception>
    /// <exception cref="BarcodeException">The logo is a PNG this package cannot decode.</exception>
    public static byte[] Write(BarcodePattern pattern, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        using var png = Render(pattern, options);
        return png.ToArray();
    }

    /// <summary>
    /// Renders the pattern as a PNG and writes it to a stream, which is left open. Nothing is written
    /// if rendering fails.
    /// </summary>
    /// <remarks>
    /// The write is synchronous, which an ASP.NET Core response body refuses by default. Send the
    /// bytes from the other overload there.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> or <paramref name="output"/> is null.</exception>
    /// <exception cref="ArgumentException">An option is out of range or not a valid colour.</exception>
    /// <exception cref="BarcodeException">The logo is a PNG this package cannot decode.</exception>
    public static void Write(BarcodePattern pattern, Stream output, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(output);

        using var png = Render(pattern, options);
        output.Write(png.GetBuffer(), 0, (int)png.Length);
    }

    /// <summary>
    /// Built in memory first, because each chunk starts with a length that is not known until the
    /// chunk is finished.
    /// </summary>
    private static MemoryStream Render(BarcodePattern pattern, BarcodeRenderOptions? options)
    {
        var o = options ?? BarcodeRenderOptions.Default;
        o.Validate();

        var png = new MemoryStream(1024);
        if (o.QrStyle is { IsDefaultLook: false } && pattern.Symbology == BarcodeSymbology.Qr)
            WriteStyled(png, new QrStyleRasterizer(pattern, o));
        else
            WritePaletted(png, pattern, o);

        PngPrimitives.WriteChunk(png, "IEND"u8, []);
        return png;
    }

    // ---- two colours, one bit a pixel ----------------------------------------------------------

    private static void WritePaletted(MemoryStream png, BarcodePattern pattern, BarcodeRenderOptions o)
    {
        var layout = new BarcodeLayout(pattern, o);
        PngPrimitives.WriteHeader(png, layout.Width, layout.Height, bitDepth: 1, colourType: 3);

        var (br, bg, bb) = HexColor.Parse(o.Background ?? "#FFFFFF");
        var (fr, fg, fb) = HexColor.Parse(o.Foreground);
        PngPrimitives.WriteChunk(png, "PLTE"u8, [br, bg, bb, fr, fg, fb]);

        // tRNS entries run in palette order, so one byte makes index 0 transparent and leaves
        // index 1 - the bars - fully opaque.
        if (o.Background is null)
            PngPrimitives.WriteChunk(png, "tRNS"u8, [0]);

        var chunk = PngPrimitives.BeginChunk(png, "IDAT"u8);
        using (var zlib = new ZLibStream(png, CompressionLevel.Optimal, leaveOpen: true))
        using (var lines = new ScanlineWriter(zlib, (int)((layout.Width + 7L) / 8), layout.Height))
        {
            DrawPaletted(lines, pattern, layout);
            lines.Flush();
        }
        PngPrimitives.EndChunk(png, chunk);
    }

    /// <summary>
    /// Draws top to bottom. Every line of a barcode is the same as many of its neighbours, so each
    /// distinct one is drawn once and repeated.
    /// </summary>
    private static void DrawPaletted(ScanlineWriter lines, BarcodePattern pattern, BarcodeLayout layout)
    {
        lines.Repeat(layout.QuietZone);
        DrawBearerBar(lines, layout);

        for (var row = 0; row < pattern.RowCount; row++)
        {
            var modules = pattern.Row(row);
            var position = 0;
            while (ModuleBits.NextRun(modules, position, out var first, out var length))
            {
                FillBits(lines.Line, layout.QuietZone + (first * layout.Module), length * layout.Module);
                position = first + length;
            }
            lines.Repeat(layout.RowHeight);
        }

        DrawBearerBar(lines, layout);
        lines.Repeat(layout.QuietZone);

        if (!layout.HasCaption)
            return;

        var caption = new CaptionRasterizer(layout, pattern.Caption!);
        lines.Repeat(caption.Top - layout.SymbolHeight);
        for (var fontRow = 0; fontRow < BitmapFont5x7.GlyphHeight; fontRow++)
        {
            var column = 0;
            while (caption.NextRun(fontRow, ref column, out var x, out var width))
                FillBits(lines.Line, x, width);
            lines.Repeat(caption.Scale);
        }
        lines.Repeat(layout.Height - caption.Top - (BitmapFont5x7.GlyphHeight * caption.Scale));
    }

    private static void DrawBearerBar(ScanlineWriter lines, BarcodeLayout layout)
    {
        if (layout.BearerBarHeight == 0)
            return;

        FillBits(lines.Line, 0, layout.Width);
        lines.Repeat(layout.BearerBarHeight);
    }

    /// <summary>Sets a run of pixels. They pack most significant bit first within each byte.</summary>
    private static void FillBits(Span<byte> line, int start, int length)
    {
        var last = start + length - 1;
        var firstByte = start >> 3;
        var lastByte = last >> 3;
        var firstMask = 0xFF >> (start & 7);
        var lastMask = 0xFF << (7 - (last & 7));

        if (firstByte == lastByte)
        {
            line[firstByte] |= (byte)(firstMask & lastMask);
            return;
        }

        line[firstByte] |= (byte)firstMask;
        line[(firstByte + 1)..lastByte].Fill(0xFF);
        line[lastByte] |= (byte)lastMask;
    }

    // ---- styled --------------------------------------------------------------------------------

    private static void WriteStyled(MemoryStream png, QrStyleRasterizer raster)
    {
        if (raster.HasFlatColours)
            WriteStyledPaletted(png, raster);
        else
            WriteTruecolour(png, raster);
    }

    /// <summary>
    /// Without a gradient or a logo every pixel is one of a few dozen colours, so one byte each is
    /// enough. That is a third of the data to compress.
    /// </summary>
    private static void WriteStyledPaletted(MemoryStream png, QrStyleRasterizer raster)
    {
        PngPrimitives.WriteHeader(png, raster.Width, raster.Height, bitDepth: 8, colourType: 3);

        Span<byte> colours = stackalloc byte[raster.Palette.Length * 3];
        Span<byte> alphas = stackalloc byte[raster.Palette.Length];
        for (var i = 0; i < raster.Palette.Length; i++)
        {
            var colour = raster.Palette[i];
            colours[i * 3] = colour.R;
            colours[(i * 3) + 1] = colour.G;
            colours[(i * 3) + 2] = colour.B;
            alphas[i] = colour.A;
        }

        PngPrimitives.WriteChunk(png, "PLTE"u8, colours);
        if (!raster.IsOpaque)
            PngPrimitives.WriteChunk(png, "tRNS"u8, alphas);

        var chunk = PngPrimitives.BeginChunk(png, "IDAT"u8);
        using (var zlib = new ZLibStream(png, CompressionLevel.Optimal, leaveOpen: true))
        using (var lines = new ScanlineWriter(zlib, raster.Width, raster.Height))
        {
            for (var y = 0; y < raster.Height; y++)
            {
                raster.DrawPalettedRow(y, lines.Line);
                lines.Repeat(1);
            }
            lines.Flush();
        }
        PngPrimitives.EndChunk(png, chunk);
    }

    /// <summary>
    /// Colour type 2 when the background is opaque, where every alpha would be 255, and type 6 when
    /// it is transparent.
    /// </summary>
    private static void WriteTruecolour(MemoryStream png, QrStyleRasterizer raster)
    {
        PngPrimitives.WriteHeader(png, raster.Width, raster.Height, bitDepth: 8,
            colourType: raster.IsOpaque ? (byte)2 : (byte)6);

        // Cannot overflow: the rasteriser has already refused anything that large.
        var pixels = new Rgba[raster.Width];
        var channels = raster.IsOpaque ? 3 : 4;

        var chunk = PngPrimitives.BeginChunk(png, "IDAT"u8);
        using (var zlib = new ZLibStream(png, CompressionLevel.Optimal, leaveOpen: true))
        using (var lines = new ScanlineWriter(zlib, checked(raster.Width * channels), raster.Height))
        {
            for (var y = 0; y < raster.Height; y++)
            {
                raster.DrawRow(y, pixels);

                if (raster.IsOpaque)
                {
                    var line = lines.Line;
                    for (int x = 0, i = 0; x < pixels.Length; x++, i += 3)
                    {
                        var pixel = pixels[x];
                        line[i + 2] = pixel.B;
                        line[i + 1] = pixel.G;
                        line[i] = pixel.R;
                    }
                }
                else
                {
                    MemoryMarshal.AsBytes(pixels.AsSpan()).CopyTo(lines.Line);
                }

                lines.Repeat(1);
            }
            lines.Flush();
        }
        PngPrimitives.EndChunk(png, chunk);
    }

    /// <summary>
    /// Gathers scanlines into blocks before compressing them, because a call into zlib costs far more
    /// than copying one short line.
    /// </summary>
    private sealed class ScanlineWriter : IDisposable
    {
        private const int BlockSize = 32 * 1024;

        private readonly Stream _output;
        private readonly int _length;     // one scanline, with the filter byte in front of it
        private readonly byte[] _line;
        private readonly byte[] _block;
        private readonly int _capacity;   // whole lines only
        private int _used;

        public ScanlineWriter(Stream output, int stride, int lines)
        {
            _output = output;
            _length = checked(stride + 1);
            _line = ArrayPool<byte>.Shared.Rent(_length);
            _line.AsSpan(0, _length).Clear();   // filter 0, none: a barcode deflates well without one
            _capacity = (int)Math.Min(lines, Math.Max(1, BlockSize / _length)) * _length;
            _block = ArrayPool<byte>.Shared.Rent(_capacity);
        }

        /// <summary>The next line to be written, clear to begin with.</summary>
        public Span<byte> Line => _line.AsSpan(1, _length - 1);

        /// <summary>Writes the line this many times, then clears it.</summary>
        public void Repeat(int count)
        {
            var line = _line.AsSpan(0, _length);
            for (var i = 0; i < count; i++)
            {
                line.CopyTo(_block.AsSpan(_used));
                _used += _length;
                if (_used == _capacity)
                    Flush();
            }
            line.Clear();
        }

        /// <summary>
        /// Writes out what has been gathered. Call it after the last line: disposing only returns the
        /// buffers, so that a failure part-way is not followed by more writing.
        /// </summary>
        public void Flush()
        {
            _output.Write(_block, 0, _used);
            _used = 0;
        }

        public void Dispose()
        {
            ArrayPool<byte>.Shared.Return(_line);
            ArrayPool<byte>.Shared.Return(_block);
        }
    }
}
