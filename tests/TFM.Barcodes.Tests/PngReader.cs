using System.Buffers.Binary;
using System.IO.Compression;

namespace TFM.Barcodes.Tests;

/// <summary>
/// A minimal PNG reader for the 1-bit paletted files <see cref="BarcodePngWriter"/> produces, so
/// the writer can be checked by decoding its output rather than by inspecting bytes.
/// </summary>
/// <remarks>
/// It validates every chunk CRC and inflates the image data properly, which is what makes it a
/// real check: a wrong CRC, a broken zlib header or a mis-packed scanline all fail here, and all
/// three are mistakes a hand-written encoder can plausibly make while still producing a file that
/// some lenient viewer happens to open.
/// </remarks>
internal static class PngReader
{
    internal sealed record Chunk(string Type, byte[] Data);

    internal sealed class Pixels(bool[] foreground, int width, int height)
    {
        public int Width => width;

        public int Height => height;

        /// <summary>True where the pixel is palette index 1, the foreground.</summary>
        public bool this[int x, int y] => foreground[(y * width) + x];
    }

    public static List<Chunk> ReadChunks(byte[] png)
    {
        ReadOnlySpan<byte> expectedSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!png.AsSpan(0, 8).SequenceEqual(expectedSignature))
            throw new FormatException("Not a PNG: the signature is wrong.");

        var chunks = new List<Chunk>();
        var offset = 8;

        while (offset < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            var type = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
            var data = png[(offset + 8)..(offset + 8 + length)];
            var crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length, 4));

            var computed = Crc32(png.AsSpan(offset + 4, 4 + length));
            if (computed != crc)
                throw new FormatException($"Chunk '{type}' has CRC {crc:X8} but computes {computed:X8}.");

            chunks.Add(new Chunk(type, data));
            offset += 12 + length;
        }

        return chunks;
    }

    public static Pixels ReadPixels(byte[] png)
    {
        var chunks = ReadChunks(png);

        var ihdr = chunks.Single(c => c.Type == "IHDR").Data;
        var width = BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(0, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(4, 4));
        var bitDepth = ihdr[8];
        var colourType = ihdr[9];

        if (bitDepth != 1 || colourType != 3)
            throw new FormatException($"Expected a 1-bit paletted PNG, got depth {bitDepth} type {colourType}.");

        var compressed = chunks.Where(c => c.Type == "IDAT").SelectMany(c => c.Data).ToArray();
        var raw = Inflate(compressed);

        var stride = (width + 7) / 8;
        if (raw.Length != (stride + 1) * height)
            throw new FormatException(
                $"Image data is {raw.Length} bytes; {(stride + 1) * height} expected for {width}x{height}.");

        var foreground = new bool[width * height];

        for (var y = 0; y < height; y++)
        {
            var lineStart = y * (stride + 1);

            // Only filter type 0 is emitted, so anything else means the writer changed under us.
            if (raw[lineStart] != 0)
                throw new FormatException($"Scanline {y} uses filter {raw[lineStart]}; only 0 is expected.");

            for (var x = 0; x < width; x++)
            {
                var b = raw[lineStart + 1 + (x / 8)];
                foreground[(y * width) + x] = ((b >> (7 - (x % 8))) & 1) != 0;
            }
        }

        return new Pixels(foreground, width, height);
    }

    internal sealed class RgbaPixels(byte[] rgba, int width, int height)
    {
        public int Width => width;

        public int Height => height;

        public (byte R, byte G, byte B, byte A) this[int x, int y]
        {
            get
            {
                var o = ((y * width) + x) * 4;
                return (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
            }
        }
    }

    /// <summary>
    /// Reads the 8-bit files the styled QR path produces - palette, RGB or RGBA, filter 0 only, so
    /// any writer drift shows up as a failure here.
    /// </summary>
    public static RgbaPixels ReadRgba(byte[] png)
    {
        var chunks = ReadChunks(png);

        var ihdr = chunks.Single(c => c.Type == "IHDR").Data;
        var width = BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(0, 4));
        var height = BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(4, 4));
        var bitDepth = ihdr[8];
        var colourType = ihdr[9];

        if (bitDepth != 8 || colourType is not (2 or 3 or 6))
            throw new FormatException($"Expected an 8-bit palette, RGB or RGBA PNG, got depth {bitDepth} type {colourType}.");

        var channels = colourType switch { 2 => 3, 3 => 1, _ => 4 };
        var palette = chunks.SingleOrDefault(c => c.Type == "PLTE")?.Data ?? [];
        var alphas = chunks.SingleOrDefault(c => c.Type == "tRNS")?.Data ?? [];
        var compressed = chunks.Where(c => c.Type == "IDAT").SelectMany(c => c.Data).ToArray();
        var raw = Inflate(compressed);

        var stride = width * channels;
        if (raw.Length != (stride + 1) * height)
            throw new FormatException(
                $"Image data is {raw.Length} bytes; {(stride + 1) * height} expected for {width}x{height}.");

        var rgba = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var lineStart = y * (stride + 1);

            if (raw[lineStart] != 0)
                throw new FormatException($"Scanline {y} uses filter {raw[lineStart]}; only 0 is expected.");

            for (var x = 0; x < width; x++)
            {
                var s = lineStart + 1 + (x * channels);
                var d = ((y * width) + x) * 4;

                if (colourType == 3)
                {
                    int index = raw[s];
                    palette.AsSpan(index * 3, 3).CopyTo(rgba.AsSpan(d));
                    rgba[d + 3] = index < alphas.Length ? alphas[index] : (byte)255;
                    continue;
                }

                rgba[d] = raw[s];
                rgba[d + 1] = raw[s + 1];
                rgba[d + 2] = raw[s + 2];
                rgba[d + 3] = channels == 4 ? raw[s + 3] : (byte)255;
            }
        }

        return new RgbaPixels(rgba, width, height);
    }

    /// <summary>Strips the zlib framing, inflates, and checks the Adler-32 trailer.</summary>
    private static byte[] Inflate(byte[] zlib)
    {
        if (zlib.Length < 6)
            throw new FormatException("The image data is too short to carry zlib framing.");

        // The two header bytes must pass zlib's mod-31 check.
        if (((zlib[0] << 8) | zlib[1]) % 31 != 0)
            throw new FormatException($"zlib header {zlib[0]:X2}{zlib[1]:X2} fails its mod-31 check.");

        if ((zlib[0] & 0x0F) != 8)
            throw new FormatException("zlib header does not say deflate.");

        using var input = new MemoryStream(zlib, 2, zlib.Length - 6);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);

        var raw = output.ToArray();

        var expected = BinaryPrimitives.ReadUInt32BigEndian(zlib.AsSpan(zlib.Length - 4, 4));
        var actual = Adler32(raw);

        if (expected != actual)
            throw new FormatException($"zlib Adler-32 is {expected:X8} but the data computes {actual:X8}.");

        return raw;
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

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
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
}
