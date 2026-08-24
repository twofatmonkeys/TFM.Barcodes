using System.Buffers.Binary;
using System.IO.Compression;

namespace TFM.Barcodes;

/// <summary>An image decoded to 8-bit RGBA with straight (non-premultiplied) alpha.</summary>
internal sealed record DecodedImage(int Width, int Height, byte[] Rgba);

/// <summary>
/// A minimal PNG decoder for logo embedding, written by hand to keep the package dependency-free.
/// Handles the files real image editors export: 8 bits per sample, grayscale, RGB, palette,
/// grayscale+alpha and RGBA, all five filter types, non-interlaced. Everything else is rejected
/// with a message telling the caller to re-export.
/// </summary>
internal static class PngDecoder
{
    public static DecodedImage Decode(byte[] png)
    {
        if (png.Length < PngPrimitives.Signature.Length
            || !png.AsSpan(0, PngPrimitives.Signature.Length).SequenceEqual(PngPrimitives.Signature))
            throw new BarcodeException("The logo is not a PNG - the bytes do not start with the PNG signature.");

        int width = 0, height = 0, bitDepth = 0, colorType = 0;
        byte[]? palette = null;
        byte[]? paletteAlpha = null;
        using var compressed = new MemoryStream();
        var sawHeader = false;
        var sawEnd = false;

        var position = PngPrimitives.Signature.Length;
        while (position + 12 <= png.Length && !sawEnd)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position, 4));
            if (length < 0 || position + 12 + length > png.Length)
                throw new BarcodeException("The logo PNG is truncated - a chunk runs past the end of the data.");

            var type = png.AsSpan(position + 4, 4);
            var data = png.AsSpan(position + 8, length);

            var expected = PngPrimitives.Crc32(png[(position + 4)..(position + 8)], data.ToArray());
            var actual = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position + 8 + length, 4));
            if (expected != actual)
                throw new BarcodeException("The logo PNG is corrupt - a chunk failed its CRC check.");

            if (type.SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data[..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                bitDepth = data[8];
                colorType = data[9];
                var interlace = data[12];

                if (width <= 0 || height <= 0)
                    throw new BarcodeException("The logo PNG declares an empty image.");
                if (bitDepth != 8)
                    throw new BarcodeException(
                        $"The logo PNG uses {bitDepth}-bit samples - re-export it as a standard 8-bit PNG.");
                if (colorType is not (0 or 2 or 3 or 4 or 6))
                    throw new BarcodeException($"The logo PNG uses an unknown colour type ({colorType}).");
                if (interlace != 0)
                    throw new BarcodeException("The logo PNG is interlaced - re-export it without Adam7 interlacing.");

                sawHeader = true;
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = data.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8) && colorType == 3)
            {
                // Per-palette-index alpha. Colour-key transparency for grayscale and RGB is rare
                // in logo exports and is deliberately not supported.
                paletteAlpha = data.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                sawEnd = true;
            }

            position += 12 + length;
        }

        if (!sawHeader || !sawEnd || compressed.Length == 0)
            throw new BarcodeException("The logo PNG is missing required chunks.");
        if (colorType == 3 && palette is null)
            throw new BarcodeException("The logo PNG is palette-based but has no palette.");

        var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var raw = Inflate(compressed.ToArray(), ((width * channels) + 1) * height);
        var pixels = Unfilter(raw, width, height, channels);

        return new DecodedImage(width, height, ExpandToRgba(pixels, width, height, colorType, palette, paletteAlpha));
    }

    /// <summary>Unwraps the zlib framing, inflates, and verifies the Adler-32 trailer.</summary>
    private static byte[] Inflate(byte[] zlib, int expectedLength)
    {
        if (zlib.Length < 6)
            throw new BarcodeException("The logo PNG's image data is too short to be a zlib stream.");
        if ((zlib[0] & 0x0F) != 8)
            throw new BarcodeException("The logo PNG's image data is not deflate-compressed.");
        if ((zlib[1] & 0x20) != 0)
            throw new BarcodeException("The logo PNG's image data uses a preset dictionary, which PNG forbids.");

        var raw = new byte[expectedLength];
        using (var source = new MemoryStream(zlib, 2, zlib.Length - 6))
        using (var inflate = new DeflateStream(source, CompressionMode.Decompress))
        {
            var read = 0;
            while (read < expectedLength)
            {
                var n = inflate.Read(raw, read, expectedLength - read);
                if (n == 0)
                    throw new BarcodeException("The logo PNG's image data ended early.");
                read += n;
            }

            if (inflate.ReadByte() != -1)
                throw new BarcodeException("The logo PNG's image data is longer than its dimensions allow.");
        }

        var declared = BinaryPrimitives.ReadUInt32BigEndian(zlib.AsSpan(zlib.Length - 4, 4));
        if (PngPrimitives.Adler32(raw) != declared)
            throw new BarcodeException("The logo PNG is corrupt - the image data failed its Adler-32 check.");

        return raw;
    }

    /// <summary>Undoes the per-scanline filters, returning bare pixel bytes.</summary>
    private static byte[] Unfilter(byte[] raw, int width, int height, int channels)
    {
        var stride = width * channels;
        var pixels = new byte[stride * height];

        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var line = raw.AsSpan((y * (stride + 1)) + 1, stride);
            var current = pixels.AsSpan(y * stride, stride);
            var previous = y > 0 ? pixels.AsSpan((y - 1) * stride, stride) : Span<byte>.Empty;

            for (var i = 0; i < stride; i++)
            {
                int left = i >= channels ? current[i - channels] : 0;
                int up = y > 0 ? previous[i] : 0;
                int upLeft = y > 0 && i >= channels ? previous[i - channels] : 0;

                current[i] = filter switch
                {
                    0 => line[i],
                    1 => (byte)(line[i] + left),
                    2 => (byte)(line[i] + up),
                    3 => (byte)(line[i] + ((left + up) / 2)),
                    4 => (byte)(line[i] + Paeth(left, up, upLeft)),
                    _ => throw new BarcodeException($"The logo PNG uses an unknown scanline filter ({filter})."),
                };
            }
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

    private static byte[] ExpandToRgba(byte[] pixels, int width, int height, int colorType,
        byte[]? palette, byte[]? paletteAlpha)
    {
        var rgba = new byte[width * height * 4];

        for (var i = 0; i < width * height; i++)
        {
            var o = i * 4;
            switch (colorType)
            {
                case 0:
                    rgba[o] = rgba[o + 1] = rgba[o + 2] = pixels[i];
                    rgba[o + 3] = 255;
                    break;

                case 2:
                    rgba[o] = pixels[i * 3];
                    rgba[o + 1] = pixels[(i * 3) + 1];
                    rgba[o + 2] = pixels[(i * 3) + 2];
                    rgba[o + 3] = 255;
                    break;

                case 3:
                    var index = pixels[i];
                    if (index * 3 + 2 >= palette!.Length)
                        throw new BarcodeException("The logo PNG references a palette entry that does not exist.");
                    rgba[o] = palette[index * 3];
                    rgba[o + 1] = palette[(index * 3) + 1];
                    rgba[o + 2] = palette[(index * 3) + 2];
                    rgba[o + 3] = paletteAlpha is not null && index < paletteAlpha.Length ? paletteAlpha[index] : (byte)255;
                    break;

                case 4:
                    rgba[o] = rgba[o + 1] = rgba[o + 2] = pixels[i * 2];
                    rgba[o + 3] = pixels[(i * 2) + 1];
                    break;

                default:
                    rgba[o] = pixels[i * 4];
                    rgba[o + 1] = pixels[(i * 4) + 1];
                    rgba[o + 2] = pixels[(i * 4) + 2];
                    rgba[o + 3] = pixels[(i * 4) + 3];
                    break;
            }
        }

        return rgba;
    }
}
