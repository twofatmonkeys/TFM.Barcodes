using System.Buffers.Binary;

namespace TFM.Barcodes.Tests;

/// <summary>
/// The production logo decoder, fed hand-built files covering every colour type and filter it
/// claims to support, plus the malformed files it must refuse.
/// </summary>
public class PngDecoderTests
{
    /// <summary>Builds a PNG from already-filtered scanline bytes using the writer's own plumbing.</summary>
    private static byte[] Build(int width, int height, byte bitDepth, byte colorType, byte[] filtered,
        byte[]? palette = null, byte[]? transparency = null, byte interlace = 0)
    {
        using var output = new MemoryStream();
        output.Write(PngPrimitives.Signature);

        PngPrimitives.WriteChunk(output, "IHDR", ihdr =>
        {
            PngPrimitives.WriteInt(ihdr, width);
            PngPrimitives.WriteInt(ihdr, height);
            ihdr.WriteByte(bitDepth);
            ihdr.WriteByte(colorType);
            ihdr.WriteByte(0);
            ihdr.WriteByte(0);
            ihdr.WriteByte(interlace);
        });

        if (palette is not null)
            PngPrimitives.WriteChunk(output, "PLTE", plte => plte.Write(palette));
        if (transparency is not null)
            PngPrimitives.WriteChunk(output, "tRNS", trns => trns.Write(transparency));

        PngPrimitives.WriteChunk(output, "IDAT", idat => idat.Write(PngPrimitives.Deflate(filtered)));
        PngPrimitives.WriteChunk(output, "IEND", _ => { });

        return output.ToArray();
    }

    /// <summary>Applies a PNG scanline filter forward, producing what an encoder would write.</summary>
    private static byte[] Filter(byte[] pixels, int width, int height, int channels, byte filterType)
    {
        var stride = width * channels;
        var filtered = new byte[(stride + 1) * height];

        for (var y = 0; y < height; y++)
        {
            filtered[y * (stride + 1)] = filterType;

            for (var i = 0; i < stride; i++)
            {
                int raw = pixels[(y * stride) + i];
                int left = i >= channels ? pixels[(y * stride) + i - channels] : 0;
                int up = y > 0 ? pixels[((y - 1) * stride) + i] : 0;
                int upLeft = y > 0 && i >= channels ? pixels[((y - 1) * stride) + i - channels] : 0;

                filtered[(y * (stride + 1)) + 1 + i] = filterType switch
                {
                    0 => (byte)raw,
                    1 => (byte)(raw - left),
                    2 => (byte)(raw - up),
                    3 => (byte)(raw - ((left + up) / 2)),
                    4 => (byte)(raw - Paeth(left, up, upLeft)),
                    _ => throw new ArgumentOutOfRangeException(nameof(filterType)),
                };
            }
        }

        return filtered;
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

    /// <summary>A deterministic but non-trivial 4x3 RGB test card.</summary>
    private static byte[] RgbTestCard()
    {
        var pixels = new byte[4 * 3 * 3];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)((i * 37) + 11);
        return pixels;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Every_filter_type_round_trips(byte filterType)
    {
        var pixels = RgbTestCard();
        var png = Build(4, 3, 8, 2, Filter(pixels, 4, 3, 3, filterType));

        var decoded = PngDecoder.Decode(png);

        Assert.Equal(4, decoded.Width);
        Assert.Equal(3, decoded.Height);
        for (var i = 0; i < 4 * 3; i++)
        {
            Assert.Equal(pixels[i * 3], decoded.Rgba[i * 4]);
            Assert.Equal(pixels[(i * 3) + 1], decoded.Rgba[(i * 4) + 1]);
            Assert.Equal(pixels[(i * 3) + 2], decoded.Rgba[(i * 4) + 2]);
            Assert.Equal(255, decoded.Rgba[(i * 4) + 3]);
        }
    }

    [Fact]
    public void Grayscale_expands_to_rgba()
    {
        byte[] pixels = [0, 128, 255, 64];
        var png = Build(2, 2, 8, 0, Filter(pixels, 2, 2, 1, 0));

        var decoded = PngDecoder.Decode(png);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(pixels[i], decoded.Rgba[i * 4]);
            Assert.Equal(pixels[i], decoded.Rgba[(i * 4) + 1]);
            Assert.Equal(pixels[i], decoded.Rgba[(i * 4) + 2]);
            Assert.Equal(255, decoded.Rgba[(i * 4) + 3]);
        }
    }

    [Fact]
    public void Grayscale_with_alpha_keeps_its_alpha()
    {
        byte[] pixels = [200, 100, 50, 0];
        var png = Build(2, 1, 8, 4, Filter(pixels, 2, 1, 2, 1));

        var decoded = PngDecoder.Decode(png);

        Assert.Equal([200, 200, 200, 100, 50, 50, 50, 0], decoded.Rgba);
    }

    [Fact]
    public void Palette_honours_per_index_transparency()
    {
        byte[] palette = [255, 0, 0, 0, 255, 0, 0, 0, 255];
        byte[] transparency = [255, 128];   // index 2 gets the default 255
        byte[] pixels = [0, 1, 2];
        var png = Build(3, 1, 8, 3, Filter(pixels, 3, 1, 1, 0), palette, transparency);

        var decoded = PngDecoder.Decode(png);

        Assert.Equal([255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 255], decoded.Rgba);
    }

    [Fact]
    public void Rgba_passes_straight_through()
    {
        byte[] pixels = [10, 20, 30, 40, 50, 60, 70, 80];
        var png = Build(2, 1, 8, 6, Filter(pixels, 2, 1, 4, 2));

        var decoded = PngDecoder.Decode(png);

        Assert.Equal(pixels, decoded.Rgba);
    }

    [Fact]
    public void The_writers_own_truecolor_output_decodes()
    {
        var fixture = TestLogo.Png();
        var decoded = PngDecoder.Decode(fixture);

        var pixels = PngReader.ReadRgba(fixture);
        Assert.Equal(pixels.Width, decoded.Width);
        Assert.Equal(pixels.Height, decoded.Height);
        Assert.Equal(pixels[0, 0].R, decoded.Rgba[0]);
    }

    [Fact]
    public void Sixteen_bit_files_are_rejected()
    {
        var png = Build(1, 1, 16, 2, [0, 1, 2, 3, 4, 5, 6]);
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("16-bit", error.Message);
    }

    [Fact]
    public void Interlaced_files_are_rejected()
    {
        var png = Build(2, 2, 8, 2, Filter(RgbTestCard(), 4, 3, 3, 0), interlace: 1);
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("interlaced", error.Message);
    }

    [Fact]
    public void A_corrupted_chunk_is_rejected()
    {
        var png = Build(2, 1, 8, 2, Filter([1, 2, 3, 4, 5, 6], 2, 1, 3, 0));

        // Flip a bit in the IDAT payload without fixing its CRC.
        var idatOffset = png.AsSpan().IndexOf("IDAT"u8);
        png[idatOffset + 6] ^= 0xFF;

        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("CRC", error.Message);
    }

    [Fact]
    public void Truncated_files_are_rejected()
    {
        var png = Build(2, 1, 8, 2, Filter([1, 2, 3, 4, 5, 6], 2, 1, 3, 0));
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png[..^8]));
    }

    [Fact]
    public void Non_png_bytes_are_rejected()
    {
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode([1, 2, 3]));
        Assert.Contains("signature", error.Message);
    }
}
