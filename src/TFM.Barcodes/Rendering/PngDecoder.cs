using System.Buffers.Binary;
using System.IO.Compression;

namespace TFM.Barcodes;

/// <summary>An image decoded to 8-bit RGBA with straight (non-premultiplied) alpha.</summary>
internal sealed record DecodedImage(int Width, int Height, byte[] Rgba);

/// <summary>
/// A minimal PNG decoder for logo embedding, written by hand to keep the package dependency-free.
/// Handles the files real image editors export: every colour type at up to 8 bits a sample, and all
/// five filter types, non-interlaced. Everything else is rejected with a message telling the caller
/// to re-export.
/// </summary>
/// <remarks>
/// The bytes may come from an upload, so nothing in them is trusted: every failure, however the file
/// is damaged, is a <see cref="BarcodeException"/>.
/// </remarks>
internal static class PngDecoder
{
    /// <summary>
    /// The most pixels a logo may have. Far more than one ever needs, and it stops a tiny file that
    /// claims to be enormous from exhausting memory: this many take 64 MB.
    /// </summary>
    internal const int MaxPixels = 16_777_216;

    /// <summary>A chunk's length, type and CRC.</summary>
    private const int ChunkOverhead = 12;

    public static DecodedImage Decode(byte[] png)
    {
        if (!png.AsSpan().StartsWith(PngPrimitives.Signature))
            throw new BarcodeException("The logo is not a PNG - the bytes do not start with the PNG signature.");

        Header? header = null;
        ReadOnlySpan<byte> palette = default;
        ReadOnlySpan<byte> paletteAlpha = default;
        using var compressed = new MemoryStream();
        var sawEnd = false;

        var remaining = png.AsSpan(PngPrimitives.Signature.Length);
        while (remaining.Length >= ChunkOverhead && !sawEnd)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(remaining);
            if (length > remaining.Length - ChunkOverhead)
                throw new BarcodeException("The logo PNG is truncated - a chunk runs past the end of the data.");

            // The CRC covers the type and the data, but not the length.
            var body = remaining.Slice(4, (int)length + 4);
            var type = body[..4];
            var data = body[4..];
            if (PngPrimitives.Crc32(body) != BinaryPrimitives.ReadUInt32BigEndian(remaining[(body.Length + 4)..]))
                throw new BarcodeException("The logo PNG is corrupt - a chunk failed its CRC check.");
            remaining = remaining[((int)length + ChunkOverhead)..];

            if (type.SequenceEqual("IHDR"u8))
            {
                if (header is not null)
                    throw new BarcodeException("The logo PNG has more than one header.");
                header = Header.Parse(data);
            }
            else if (header is null)
            {
                throw new BarcodeException("The logo PNG does not start with its header.");
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                if (data.Length is 0 or > 768 || data.Length % 3 != 0)
                    throw new BarcodeException($"The logo PNG has a palette of {data.Length} bytes, which is not valid.");
                palette = data;
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                // Per-palette-index alpha. Colour-key transparency for greyscale and RGB, which
                // reuses this chunk, is rare in logo exports and is deliberately not supported.
                paletteAlpha = data;
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                sawEnd = true;
            }
        }

        if (header is null || !sawEnd || compressed.Length == 0)
            throw new BarcodeException("The logo PNG is missing required chunks.");
        if (header.IsPalette && palette.IsEmpty)
            throw new BarcodeException("The logo PNG is palette-based but has no palette.");

        var raw = Inflate(new ArraySegment<byte>(compressed.GetBuffer(), 0, (int)compressed.Length), (header.Stride + 1) * header.Height);
        var pixels = Unfilter(raw, header);

        return new DecodedImage(header.Width, header.Height, ExpandToRgba(pixels, header, palette, paletteAlpha));
    }

    /// <summary>The image header, checked against everything this decoder supports.</summary>
    private sealed record Header(int Width, int Height, int BitDepth, int ColourType)
    {
        public bool IsPalette => ColourType == 3;

        private int BitsPerPixel => BitDepth * ColourType switch { 0 or 3 => 1, 2 => 3, 4 => 2, _ => 4 };

        /// <summary>Bytes in one row of pixels.</summary>
        public int Stride => ((Width * BitsPerPixel) + 7) / 8;

        /// <summary>How far back the filters look for "the pixel to the left": at least one byte.</summary>
        public int FilterDistance => Math.Max(1, BitsPerPixel / 8);

        public static Header Parse(ReadOnlySpan<byte> data)
        {
            if (data.Length != 13)
                throw new BarcodeException($"The logo PNG has a header of {data.Length} bytes instead of 13.");

            var width = BinaryPrimitives.ReadInt32BigEndian(data);
            var height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
            int bitDepth = data[8], colourType = data[9];

            if (width <= 0 || height <= 0)
                throw new BarcodeException("The logo PNG declares an empty image.");
            if ((long)width * height > MaxPixels)
                throw new BarcodeException(
                    $"The logo PNG is too large: {width} x {height} pixels, where the limit is {MaxPixels} in all.");
            if (colourType is not (0 or 2 or 3 or 4 or 6))
                throw new BarcodeException($"The logo PNG uses an unknown colour type ({colourType}).");
            if (bitDepth != 8 && !(bitDepth is 1 or 2 or 4 && colourType is 0 or 3))
                throw new BarcodeException(
                    $"The logo PNG uses {bitDepth}-bit samples - re-export it as a standard 8-bit PNG.");
            if (data[10] != 0 || data[11] != 0)
                throw new BarcodeException("The logo PNG uses an unknown compression or filter method.");
            if (data[12] != 0)
                throw new BarcodeException("The logo PNG is interlaced - re-export it without Adam7 interlacing.");

            return new Header(width, height, bitDepth, colourType);
        }
    }

    /// <summary>Unwraps the zlib framing, inflates, and verifies the Adler-32 trailer.</summary>
    private static byte[] Inflate(ArraySegment<byte> zlib, int expectedLength)
    {
        if (zlib.Count < 6)
            throw new BarcodeException("The logo PNG's image data is too short to be a zlib stream.");
        if ((zlib[0] & 0x0F) != 8)
            throw new BarcodeException("The logo PNG's image data is not deflate-compressed.");
        if (zlib[0] >> 4 > 7 || ((zlib[0] << 8) | zlib[1]) % 31 != 0)
            throw new BarcodeException("The logo PNG is corrupt - its image data has an invalid zlib header.");
        if ((zlib[1] & 0x20) != 0)
            throw new BarcodeException("The logo PNG's image data uses a preset dictionary, which PNG forbids.");

        var raw = new byte[expectedLength];
        try
        {
            using var source = new MemoryStream(zlib.Array!, zlib.Offset + 2, zlib.Count - 6);
            using var inflate = new DeflateStream(source, CompressionMode.Decompress);

            if (inflate.ReadAtLeast(raw, expectedLength, throwOnEndOfStream: false) < expectedLength)
                throw new BarcodeException("The logo PNG's image data ended early.");
            if (inflate.ReadByte() != -1)
                throw new BarcodeException("The logo PNG's image data is longer than its dimensions allow.");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // Which of the two .NET throws depends on how the data is damaged.
            throw new BarcodeException("The logo PNG is corrupt - its image data could not be decompressed.", ex);
        }

        var declared = BinaryPrimitives.ReadUInt32BigEndian(zlib[^4..]);
        if (PngPrimitives.Adler32(raw) != declared)
            throw new BarcodeException("The logo PNG is corrupt - the image data failed its Adler-32 check.");

        return raw;
    }

    /// <summary>Undoes the per-scanline filters, returning bare pixel bytes.</summary>
    private static byte[] Unfilter(byte[] raw, Header header)
    {
        var stride = header.Stride;
        var distance = header.FilterDistance;
        var pixels = new byte[stride * header.Height];

        // The row above the first counts as all zero.
        ReadOnlySpan<byte> previous = new byte[stride];

        for (var y = 0; y < header.Height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var line = raw.AsSpan((y * (stride + 1)) + 1, stride);
            var current = pixels.AsSpan(y * stride, stride);

            for (var i = 0; i < stride; i++)
            {
                int left = i >= distance ? current[i - distance] : 0;
                int up = previous[i];

                current[i] = filter switch
                {
                    0 => line[i],
                    1 => (byte)(line[i] + left),
                    2 => (byte)(line[i] + up),
                    3 => (byte)(line[i] + ((left + up) / 2)),
                    4 => (byte)(line[i] + Paeth(left, up, i >= distance ? previous[i - distance] : 0)),
                    _ => throw new BarcodeException($"The logo PNG uses an unknown scanline filter ({filter})."),
                };
            }

            previous = current;
        }

        return pixels;
    }

    private static int Paeth(int left, int up, int upLeft)
    {
        var p = left + up - upLeft;
        var pa = Math.Abs(p - left);
        var pb = Math.Abs(p - up);
        var pc = Math.Abs(p - upLeft);

        if (pa <= pb && pa <= pc)
            return left;
        return pb <= pc ? up : upLeft;
    }

    private static byte[] ExpandToRgba(byte[] pixels, Header header,
        ReadOnlySpan<byte> palette, ReadOnlySpan<byte> paletteAlpha)
    {
        var rgba = new byte[header.Width * header.Height * 4];
        var o = 0;

        for (var y = 0; y < header.Height; y++)
        {
            var row = pixels.AsSpan(y * header.Stride, header.Stride);
            for (var x = 0; x < header.Width; x++, o += 4)
            {
                var pixel = rgba.AsSpan(o, 4);
                pixel[3] = 255;

                switch (header.ColourType)
                {
                    case 0:
                        // 255 divides evenly by the largest value of every depth, so this is exact.
                        pixel[..3].Fill((byte)(Sample(row, x, header.BitDepth) * (255 / ((1 << header.BitDepth) - 1))));
                        break;

                    case 2:
                        row.Slice(x * 3, 3).CopyTo(pixel);
                        break;

                    case 3:
                        var index = Sample(row, x, header.BitDepth);
                        if (index * 3 >= palette.Length)
                            throw new BarcodeException("The logo PNG references a palette entry that does not exist.");
                        palette.Slice(index * 3, 3).CopyTo(pixel);
                        if (index < paletteAlpha.Length)
                            pixel[3] = paletteAlpha[index];
                        break;

                    case 4:
                        pixel[..3].Fill(row[x * 2]);
                        pixel[3] = row[(x * 2) + 1];
                        break;

                    default:
                        row.Slice(x * 4, 4).CopyTo(pixel);
                        break;
                }
            }
        }

        return rgba;
    }

    /// <summary>One sample of 1, 2, 4 or 8 bits, which pack most significant first.</summary>
    private static int Sample(ReadOnlySpan<byte> row, int index, int bitDepth)
    {
        var bit = index * bitDepth;
        return (row[bit >> 3] >> (8 - bitDepth - (bit & 7))) & ((1 << bitDepth) - 1);
    }
}
