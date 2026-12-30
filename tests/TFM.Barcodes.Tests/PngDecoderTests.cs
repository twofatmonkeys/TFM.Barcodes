namespace TFM.Barcodes.Tests;

/// <summary>
/// The production logo decoder, fed hand-built files covering every colour type and filter it
/// claims to support, plus the malformed files it must refuse.
/// </summary>
public class PngDecoderTests
{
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
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void Low_bit_depth_greyscale_spreads_over_the_full_range(byte bitDepth)
    {
        // One row holding every value the depth can express, and one extra pixel so the last byte is
        // only part used.
        var levels = 1 << bitDepth;
        var row = PackSamples([.. Enumerable.Range(0, levels), 0], bitDepth);
        var decoded = PngDecoder.Decode(PngBuilder.Build(levels + 1, 1, bitDepth, 0, [0, .. row]));

        for (var value = 0; value < levels; value++)
        {
            var grey = (byte)(value * 255 / (levels - 1));
            Assert.Equal([grey, grey, grey, 255], decoded.Rgba[(value * 4)..((value * 4) + 4)]);
        }
        Assert.Equal([0, 0, 0, 255], decoded.Rgba[^4..]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void Low_bit_depth_palettes_decode_through_every_filter(byte bitDepth)
    {
        const int Width = 11;
        var colours = 1 << bitDepth;
        byte[] palette = [.. Enumerable.Range(0, colours * 3).Select(i => (byte)(255 - (i * 5)))];
        byte[] alpha = [0, 128];

        for (byte filter = 0; filter <= 4; filter++)
        {
            int[][] rows = [.. Enumerable.Range(0, 3).Select(y =>
                Enumerable.Range(0, Width).Select(x => ((x * 3) + y) % colours).ToArray())];
            byte[] packed = [.. rows.SelectMany(row => PackSamples(row, bitDepth))];
            var stride = packed.Length / 3;

            // Below 8 bits the filters work on whole bytes, exactly as for one byte a pixel.
            var decoded = PngDecoder.Decode(PngBuilder.Build(Width, 3, bitDepth, 3,
                Filter(packed, stride, 3, 1, filter), palette, alpha));

            for (var i = 0; i < Width * 3; i++)
            {
                var index = rows[i / Width][i % Width];
                Assert.Equal(
                    [palette[index * 3], palette[(index * 3) + 1], palette[(index * 3) + 2], index < 2 ? alpha[index] : (byte)255],
                    decoded.Rgba[(i * 4)..((i * 4) + 4)]);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void Low_bit_depths_are_refused_where_png_does_not_allow_them(byte colourType) =>
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(PngBuilder.Build(1, 1, 4, colourType, [0, 0, 0])));

    /// <summary>Packs one row of samples, most significant first, padded to a whole byte.</summary>
    private static byte[] PackSamples(int[] samples, int bitDepth)
    {
        var bits = string.Concat(samples.Select(s => Convert.ToString(s, 2).PadLeft(bitDepth, '0')));
        bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
        return [.. bits.Chunk(8).Select(b => Convert.ToByte(new string(b), 2))];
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
        var png = PngBuilder.Build(4, 3, 8, 2, Filter(pixels, 4, 3, 3, filterType));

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
        var png = PngBuilder.Build(2, 2, 8, 0, Filter(pixels, 2, 2, 1, 0));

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
        var png = PngBuilder.Build(2, 1, 8, 4, Filter(pixels, 2, 1, 2, 1));

        var decoded = PngDecoder.Decode(png);

        Assert.Equal([200, 200, 200, 100, 50, 50, 50, 0], decoded.Rgba);
    }

    [Fact]
    public void Palette_honours_per_index_transparency()
    {
        byte[] palette = [255, 0, 0, 0, 255, 0, 0, 0, 255];
        byte[] transparency = [255, 128];   // index 2 gets the default 255
        byte[] pixels = [0, 1, 2];
        var png = PngBuilder.Build(3, 1, 8, 3, Filter(pixels, 3, 1, 1, 0), palette, transparency);

        var decoded = PngDecoder.Decode(png);

        Assert.Equal([255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 255], decoded.Rgba);
    }

    [Fact]
    public void Rgba_passes_straight_through()
    {
        byte[] pixels = [10, 20, 30, 40, 50, 60, 70, 80];
        var png = PngBuilder.Build(2, 1, 8, 6, Filter(pixels, 2, 1, 4, 2));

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
        var png = PngBuilder.Build(1, 1, 16, 2, [0, 1, 2, 3, 4, 5, 6]);
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("16-bit", error.Message);
    }

    [Fact]
    public void Interlaced_files_are_rejected()
    {
        var png = PngBuilder.Build(2, 2, 8, 2, Filter(RgbTestCard(), 4, 3, 3, 0), interlace: 1);
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("interlaced", error.Message);
    }

    [Fact]
    public void A_corrupted_chunk_is_rejected()
    {
        var png = PngBuilder.Build(2, 1, 8, 2, Filter([1, 2, 3, 4, 5, 6], 2, 1, 3, 0));

        // Flip a bit in the IDAT payload without fixing its CRC.
        var idatOffset = png.AsSpan().IndexOf("IDAT"u8);
        png[idatOffset + 6] ^= 0xFF;

        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("CRC", error.Message);
    }

    [Fact]
    public void Truncated_files_are_rejected()
    {
        var png = PngBuilder.Build(2, 1, 8, 2, Filter([1, 2, 3, 4, 5, 6], 2, 1, 3, 0));
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png[..^8]));
    }

    [Fact]
    public void Non_png_bytes_are_rejected()
    {
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode([1, 2, 3]));
        Assert.Contains("signature", error.Message);
    }

    // ---- malformed structure -------------------------------------------------------------------

    private static byte[] FromChunks(params (string Type, byte[] Data)[] chunks)
    {
        using var output = new MemoryStream();
        PngBuilder.Start(output);
        foreach (var (type, data) in chunks)
            PngBuilder.Chunk(output, type, data);
        return output.ToArray();
    }

    /// <summary>IHDR for an 8-bit RGB image of the given size.</summary>
    private static byte[] Header(int width, int height) =>
        PngReader.ReadChunks(PngBuilder.Build(width, height, 8, 2, [0]))[0].Data;

    [Fact]
    public void A_short_header_chunk_is_rejected()
    {
        var png = FromChunks(("IHDR", [0, 0, 0, 1]), ("IDAT", PngBuilder.Zlib([0, 1, 2, 3])), ("IEND", []));
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
    }

    [Fact]
    public void A_chunk_length_near_the_integer_limit_is_rejected()
    {
        var png = PngBuilder.Build(1, 1, 8, 2, [0, 1, 2, 3]);
        new byte[] { 0x7F, 0xFF, 0xFF, 0xFF }.CopyTo(png, 8);

        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("truncated", error.Message);
    }

    [Fact]
    public void Corrupt_deflate_data_is_reported_with_its_cause()
    {
        // A valid zlib header, then a reserved deflate block type.
        var png = FromChunks(("IHDR", Header(1, 1)), ("IDAT", [0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0]), ("IEND", []));

        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.NotNull(error.InnerException);
    }

    [Theory]
    [InlineData(0x78, 0x9D)]   // fails the header's own check, a multiple of 31
    [InlineData(0x88, 0x1C)]   // passes it, but declares a 64 KB window where 32 KB is the most allowed
    [InlineData(0x77, 0x85)]   // not deflate
    [InlineData(0x78, 0xBB)]   // preset dictionary
    public void An_invalid_zlib_header_is_rejected(byte first, byte second)
    {
        // Everything after the header is good, so only the header can be what is refused.
        var zlib = PngBuilder.Zlib([0, 1, 2, 3]);
        Assert.Equal([1, 2, 3, 255], PngDecoder.Decode(
            FromChunks(("IHDR", Header(1, 1)), ("IDAT", zlib), ("IEND", []))).Rgba);

        zlib[0] = first;
        zlib[1] = second;
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(
            FromChunks(("IHDR", Header(1, 1)), ("IDAT", zlib), ("IEND", []))));
    }

    [Theory]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(65535, 65535)]
    public void Dimensions_too_large_to_decode_are_rejected_before_allocating(int width, int height)
    {
        var png = FromChunks(("IHDR", Header(width, height)), ("IDAT", PngBuilder.Zlib([0])), ("IEND", []));
        var error = Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
        Assert.Contains("too large", error.Message);
    }

    [Fact]
    public void Unknown_compression_and_filter_methods_are_rejected()
    {
        byte[] scanline = [0, 1, 2, 3];
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(PngBuilder.Build(1, 1, 8, 2, scanline, compression: 1)));
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(PngBuilder.Build(1, 1, 8, 2, scanline, filterMethod: 1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(771)]
    public void A_palette_of_an_impossible_length_is_rejected(int length)
    {
        var png = PngBuilder.Build(1, 1, 8, 3, [0, 0], palette: new byte[length]);
        Assert.Throws<BarcodeException>(() => PngDecoder.Decode(png));
    }

    [Fact]
    public void Mutated_files_only_ever_fail_with_a_barcode_exception()
    {
        // Every chunk keeps a valid CRC, so the damage reaches the parsing code behind it.
        var random = new Random(20261231);
        var chunks = PngReader.ReadChunks(TestLogo.Png());

        for (var round = 0; round < 3000; round++)
        {
            var mutated = chunks.Select(c => (c.Type, Data: (byte[])c.Data.Clone())).ToArray();
            var data = mutated[random.Next(mutated.Length)].Data;
            for (var flips = random.Next(1, 4); flips > 0 && data.Length > 0; flips--)
                data[random.Next(data.Length)] = (byte)random.Next(256);

            try
            {
                PngDecoder.Decode(FromChunks(mutated));
            }
            catch (BarcodeException)
            {
                // The one acceptable failure.
            }
        }
    }
}
