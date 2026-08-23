using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;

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
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Renders the pattern as PNG bytes.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    public static byte[] Write(BarcodePattern pattern, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var o = options ?? BarcodeRenderOptions.Default;
        o.Validate();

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

    private static void DrawCaption(bool[] canvas, BarcodeLayout layout, string caption)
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

                    Fill(canvas, layout,
                        glyphX + (column * scale), originY + (row * scale), scale);
                }
            }
        }
    }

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

    private static byte[] Encode(bool[] canvas, int width, int height, BarcodeRenderOptions o)
    {
        using var output = new MemoryStream();
        output.Write(Signature);

        // Bit depth 1, colour type 3 (palette): two colours is all a barcode has.
        WriteChunk(output, "IHDR", ihdr =>
        {
            WriteInt(ihdr, width);
            WriteInt(ihdr, height);
            ihdr.WriteByte(1);   // bit depth
            ihdr.WriteByte(3);   // colour type: indexed
            ihdr.WriteByte(0);   // compression: deflate
            ihdr.WriteByte(0);   // filter: adaptive
            ihdr.WriteByte(0);   // interlace: none
        });

        var background = ParseColour(o.Background ?? "#FFFFFF");
        var foreground = ParseColour(o.Foreground);

        WriteChunk(output, "PLTE", plte =>
        {
            plte.Write(background);
            plte.Write(foreground);
        });

        if (o.Background is null)
        {
            // tRNS entries run in palette order, so one byte makes index 0 transparent and leaves
            // index 1 - the bars - fully opaque.
            WriteChunk(output, "tRNS", trns => trns.WriteByte(0));
        }

        WriteChunk(output, "IDAT", idat => idat.Write(Deflate(PackScanlines(canvas, width, height))));
        WriteChunk(output, "IEND", _ => { });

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

    /// <summary>Wraps raw deflate output in the zlib framing PNG requires.</summary>
    private static byte[] Deflate(byte[] raw)
    {
        using var buffer = new MemoryStream();

        // zlib header: deflate, 32K window, default level. 0x78 0x01 satisfies the mod-31 check.
        buffer.WriteByte(0x78);
        buffer.WriteByte(0x01);

        using (var deflate = new DeflateStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(raw);

        // zlib trailer: Adler-32 of the uncompressed data, big-endian.
        WriteInt(buffer, unchecked((int)Adler32(raw)));

        return buffer.ToArray();
    }

    private static void WriteChunk(Stream output, string type, Action<MemoryStream> writeData)
    {
        using var data = new MemoryStream();
        writeData(data);
        var payload = data.ToArray();

        WriteInt(output, payload.Length);

        var typeBytes = new byte[4];
        for (var i = 0; i < 4; i++)
            typeBytes[i] = (byte)type[i];

        output.Write(typeBytes);
        output.Write(payload);

        // The CRC covers the type and the data, but not the length.
        var crc = Crc32(typeBytes, payload);
        WriteInt(output, unchecked((int)crc));
    }

    private static void WriteInt(Stream output, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        output.Write(buffer);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;

        foreach (var b in first)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

        foreach (var b in second)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint Adler32(byte[] data)
    {
        const uint Modulus = 65521;
        uint a = 1, b = 0;

        foreach (var value in data)
        {
            a = (a + value) % Modulus;
            b = (b + a) % Modulus;
        }

        return (b << 16) | a;
    }

    private static byte[] ParseColour(string value)
    {
        var hex = value.StartsWith('#') ? value[1..] : value;

        if (hex.Length == 3)
            hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);

        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            throw new ArgumentException($"'{value}' is not a hex colour like #000000.", nameof(value));

        return [(byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb];
    }
}
