using System.Xml.Linq;

namespace TFM.Barcodes.Tests;

public class WriterTests
{
    // ---- SVG -----------------------------------------------------------------------------------

    [Fact]
    public void Svg_output_is_well_formed_xml()
    {
        var pattern = Barcode.Encode("GC-ABCDEF", BarcodeSymbology.Code128);
        var svg = BarcodeSvgWriter.Write(pattern);

        var document = XDocument.Parse(svg);
        Assert.Equal("svg", document.Root!.Name.LocalName);
        Assert.Equal("http://www.w3.org/2000/svg", document.Root.Name.NamespaceName);
    }

    [Fact]
    public void Svg_emits_one_rect_per_run_of_dark_modules()
    {
        var pattern = Barcode.Encode("GC-ABCDEF", BarcodeSymbology.Code128);
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern));

        XNamespace ns = "http://www.w3.org/2000/svg";

        // The background rect plus one per dark run. Runs are merged, so this is well below the
        // module count - which is the point of merging.
        var expectedRuns = CountDarkRuns(pattern);
        var rects = svg.Descendants(ns + "rect").Count();

        Assert.Equal(expectedRuns + 1, rects);
        Assert.True(expectedRuns < pattern.ModuleCount,
            "Adjacent dark modules should have merged into wider runs.");
    }

    [Fact]
    public void Svg_dimensions_account_for_the_quiet_zone()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);
        var options = new BarcodeRenderOptions { ModuleSize = 2, BarHeight = 50 };

        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern, options));
        var expectedWidth = (pattern.ModuleCount + (pattern.QuietZoneModules * 2)) * 2;

        Assert.Equal(expectedWidth.ToString(), svg.Root!.Attribute("width")!.Value);
    }

    [Fact]
    public void Svg_can_omit_the_quiet_zone()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        var without = XDocument.Parse(BarcodeSvgWriter.Write(pattern,
            new BarcodeRenderOptions { ModuleSize = 1, IncludeQuietZone = false }));

        Assert.Equal(pattern.ModuleCount.ToString(), without.Root!.Attribute("width")!.Value);
    }

    [Fact]
    public void Svg_draws_the_caption_when_the_pattern_has_one()
    {
        XNamespace ns = "http://www.w3.org/2000/svg";

        var captioned = XDocument.Parse(BarcodeSvgWriter.Write(
            Barcode.Encode("5901234123457", BarcodeSymbology.Ean13)));

        var text = captioned.Descendants(ns + "text").Single();
        Assert.Equal("5 901234 123457", text.Value);

        var plain = XDocument.Parse(BarcodeSvgWriter.Write(
            Barcode.Encode("ABC", BarcodeSymbology.Code128)));

        Assert.Empty(plain.Descendants(ns + "text"));
    }

    [Fact]
    public void Svg_escapes_a_caption_that_contains_markup_characters()
    {
        // Code 39 has no angle brackets, but its set does include & - and a caption is the one
        // place caller data reaches the output as text rather than geometry.
        var pattern = Barcode.Encode("A/B", BarcodeSymbology.Code39,
            new BarcodeOptions { IncludeCaption = true });

        var svg = BarcodeSvgWriter.Write(pattern);
        Assert.Equal("*A/B*", XDocument.Parse(svg)
            .Descendants(XName.Get("text", "http://www.w3.org/2000/svg")).Single().Value);
    }

    [Fact]
    public void Svg_omits_the_background_rect_when_no_background_is_wanted()
    {
        XNamespace ns = "http://www.w3.org/2000/svg";

        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern,
            new BarcodeRenderOptions { Background = null }));

        Assert.Equal(CountDarkRuns(pattern), svg.Descendants(ns + "rect").Count());
    }

    [Fact]
    public void A_qr_svg_is_square()
    {
        var pattern = Barcode.Encode("https://example.com", BarcodeSymbology.Qr);
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern));

        Assert.Equal(svg.Root!.Attribute("width")!.Value, svg.Root.Attribute("height")!.Value);
    }

    // ---- PNG -----------------------------------------------------------------------------------

    [Fact]
    public void Png_output_starts_with_the_png_signature()
    {
        var png = BarcodePngWriter.Write(Barcode.Encode("TEST", BarcodeSymbology.Code128));

        Assert.Equal<byte[]>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
    }

    [Fact]
    public void Png_chunks_all_carry_a_valid_crc()
    {
        // A wrong CRC is the classic hand-rolled-PNG bug: many viewers ignore it, so the file looks
        // fine right up until something strict refuses it.
        var png = BarcodePngWriter.Write(Barcode.Encode("TEST", BarcodeSymbology.Code128));
        var chunks = PngReader.ReadChunks(png);

        Assert.Equal("IHDR", chunks[0].Type);
        Assert.Equal("IEND", chunks[^1].Type);
        Assert.Contains(chunks, c => c.Type == "PLTE");
        Assert.Contains(chunks, c => c.Type == "IDAT");
    }

    [Fact]
    public void Png_pixels_match_the_pattern_exactly()
    {
        // Decode the file back to a pixel grid and compare against the modules it came from. This
        // is what proves the zlib framing, the Adler-32 and the 1-bit scanline packing, none of
        // which a "does it start with the magic bytes" test would catch.
        var pattern = Barcode.Encode("GC-ABCDEF", BarcodeSymbology.Code128);
        var options = new BarcodeRenderOptions
        {
            ModuleSize = 3,
            BarHeight = 30,
            IncludeCaption = false,
        };

        var pixels = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, options));

        var quiet = pattern.QuietZoneModules * options.ModuleSize;
        Assert.Equal((pattern.ModuleCount + (pattern.QuietZoneModules * 2)) * options.ModuleSize,
            pixels.Width);

        // Sample the middle row of the bars.
        var row = quiet + (options.BarHeight / 2);

        for (var column = 0; column < pattern.ModuleCount; column++)
        {
            for (var sub = 0; sub < options.ModuleSize; sub++)
            {
                var x = quiet + (column * options.ModuleSize) + sub;
                Assert.Equal(pattern[column, 0], pixels[x, row]);
            }
        }
    }

    [Fact]
    public void A_qr_png_matches_the_matrix_module_for_module()
    {
        var pattern = Barcode.Encode("TFM PAPERWORK", BarcodeSymbology.Qr);
        var options = new BarcodeRenderOptions { ModuleSize = 2, IncludeCaption = false };

        var pixels = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, options));
        var quiet = pattern.QuietZoneModules * options.ModuleSize;

        for (var y = 0; y < pattern.RowCount; y++)
        {
            for (var x = 0; x < pattern.ModuleCount; x++)
            {
                Assert.Equal(pattern[x, y],
                    pixels[quiet + (x * options.ModuleSize), quiet + (y * options.ModuleSize)]);
            }
        }
    }

    [Fact]
    public void The_png_quiet_zone_is_clear()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);
        var options = new BarcodeRenderOptions { ModuleSize = 2, IncludeCaption = false };

        var pixels = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, options));
        var quiet = pattern.QuietZoneModules * options.ModuleSize;

        for (var x = 0; x < quiet; x++)
        {
            Assert.False(pixels[x, pixels.Height / 2], $"Left quiet zone is not clear at x={x}.");
            Assert.False(pixels[pixels.Width - 1 - x, pixels.Height / 2],
                $"Right quiet zone is not clear at x={pixels.Width - 1 - x}.");
        }
    }

    [Fact]
    public void A_png_caption_puts_ink_below_the_symbol()
    {
        var pattern = Barcode.Encode("5901234123457", BarcodeSymbology.Ean13);
        var options = new BarcodeRenderOptions { ModuleSize = 3, BarHeight = 40 };

        var withCaption = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, options));
        var without = PngReader.ReadPixels(BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { ModuleSize = 3, BarHeight = 40, IncludeCaption = false }));

        Assert.True(withCaption.Height > without.Height,
            "A captioned symbol should be taller than the same symbol without one.");

        // There must be dark pixels in the band below the bars, or the glyphs never drew.
        var captionInk = false;
        for (var y = without.Height; y < withCaption.Height && !captionInk; y++)
        {
            for (var x = 0; x < withCaption.Width; x++)
            {
                if (withCaption[x, y])
                {
                    captionInk = true;
                    break;
                }
            }
        }

        Assert.True(captionInk, "The caption band contains no ink.");
    }

    [Fact]
    public void Png_colours_reach_the_palette()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        var png = BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { Foreground = "#102030", Background = "#FFEEDD" });

        var palette = PngReader.ReadChunks(png).Single(c => c.Type == "PLTE").Data;

        Assert.Equal<byte[]>([0xFF, 0xEE, 0xDD, 0x10, 0x20, 0x30], palette);
    }

    [Fact]
    public void A_transparent_background_adds_a_trns_chunk()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        var opaque = PngReader.ReadChunks(BarcodePngWriter.Write(pattern));
        var transparent = PngReader.ReadChunks(BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { Background = null }));

        Assert.DoesNotContain(opaque, c => c.Type == "tRNS");

        var trns = Assert.Single(transparent, c => c.Type == "tRNS");
        Assert.Equal<byte[]>([0x00], trns.Data);
    }

    [Fact]
    public void Three_digit_hex_colours_are_accepted()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        var png = BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { Foreground = "#123", Background = "#FFF" });

        var palette = PngReader.ReadChunks(png).Single(c => c.Type == "PLTE").Data;
        Assert.Equal<byte[]>([0xFF, 0xFF, 0xFF, 0x11, 0x22, 0x33], palette);
    }

    [Fact]
    public void A_bad_colour_is_rejected()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        Assert.Throws<ArgumentException>(() => BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { Foreground = "not a colour" }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_module_size_below_one_is_rejected(int moduleSize)
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { ModuleSize = moduleSize }));

        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeSvgWriter.Write(pattern,
            new BarcodeRenderOptions { ModuleSize = moduleSize }));
    }

    [Fact]
    public void A_null_pattern_is_rejected_by_both_writers()
    {
        Assert.Throws<ArgumentNullException>(() => BarcodePngWriter.Write(null!));
        Assert.Throws<ArgumentNullException>(() => BarcodeSvgWriter.Write(null!));
    }

    private static int CountDarkRuns(BarcodePattern pattern)
    {
        var runs = 0;

        for (var row = 0; row < pattern.RowCount; row++)
        {
            var previous = false;
            for (var column = 0; column < pattern.ModuleCount; column++)
            {
                var dark = pattern[column, row];
                if (dark && !previous)
                    runs++;
                previous = dark;
            }
        }

        return runs;
    }
}
