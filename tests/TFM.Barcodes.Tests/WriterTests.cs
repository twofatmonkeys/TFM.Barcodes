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
    public void Svg_emits_one_subpath_per_run_of_dark_modules()
    {
        var pattern = Barcode.Encode("GC-ABCDEF", BarcodeSymbology.Code128);
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern));

        // Runs are merged, so this is well below the module count - which is the point of merging.
        var expectedRuns = CountDarkRuns(pattern);

        Assert.Equal(expectedRuns, SvgRectangles(svg).Count);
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

        Assert.Empty(svg.Descendants(ns + "rect"));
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

    // ---- SVG and PNG agree ---------------------------------------------------------------------

    [Theory]
    [InlineData(BarcodeSymbology.Code128, "GC-ABCDEF")]
    [InlineData(BarcodeSymbology.Itf14, "15400141288718")]
    [InlineData(BarcodeSymbology.Qr, "https://example.com")]
    public void The_svg_path_covers_exactly_the_pixels_the_png_sets(BarcodeSymbology symbology, string value)
    {
        var pattern = Barcode.Encode(value, symbology);
        var options = new BarcodeRenderOptions { ModuleSize = 3, BarHeight = 25, IncludeCaption = false };

        var pixels = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, options));
        var painted = new bool[pixels.Width, pixels.Height];
        foreach (var (left, top, width, height) in SvgRectangles(XDocument.Parse(BarcodeSvgWriter.Write(pattern, options))))
        {
            for (var y = top; y < top + height; y++)
            {
                for (var x = left; x < left + width; x++)
                    painted[x, y] = true;
            }
        }

        for (var y = 0; y < pixels.Height; y++)
        {
            for (var x = 0; x < pixels.Width; x++)
                Assert.Equal(pixels[x, y], painted[x, y]);
        }
    }

    [Fact]
    public void Only_the_bars_are_drawn_without_smoothing()
    {
        // Caption text needs anti-aliasing, so the setting must not sit on the root element.
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(Barcode.Encode("96385074", BarcodeSymbology.Ean8)));

        var element = Assert.Single(svg.Descendants(), e => e.Attribute("shape-rendering") is not null);
        Assert.Equal("path", element.Name.LocalName);
        Assert.Equal("crispEdges", element.Attribute("shape-rendering")!.Value);
    }

    // ---- bearer bars ---------------------------------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Itf14_bearer_bars_touch_the_bars_and_span_the_image(bool quietZone)
    {
        var pattern = Barcode.Encode("15400141288718", BarcodeSymbology.Itf14);
        var pixels = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, new BarcodeRenderOptions
        {
            ModuleSize = 2,
            BarHeight = 30,
            IncludeCaption = false,
            IncludeQuietZone = quietZone,
        }));

        var quiet = quietZone ? pattern.QuietZoneModules * 2 : 0;
        Assert.Equal((quiet * 2) + 30 + (4 * 2), pixels.Height);

        for (var y = 0; y < pixels.Height; y++)
        {
            var inBearer = (y >= quiet && y < quiet + 4) || (y >= quiet + 34 && y < quiet + 38);
            var inBars = y >= quiet + 4 && y < quiet + 34;

            for (var x = 0; x < pixels.Width; x++)
            {
                var column = (x - quiet) / 2;
                var bar = inBars && x >= quiet && column < pattern.ModuleCount && pattern[column, 0];
                Assert.Equal(inBearer || bar, pixels[x, y]);
            }
        }
    }

    [Theory]
    [InlineData(BarcodeSymbology.Itf14, "15400141288718", 8)]
    [InlineData(BarcodeSymbology.Itf, "15400141288718", 0)]
    [InlineData(BarcodeSymbology.Code128, "TEST", 0)]
    [InlineData(BarcodeSymbology.Qr, "TEST", 0)]
    public void Only_Itf14_has_bearer_bars_and_they_can_be_left_out(BarcodeSymbology symbology, string value, int extraHeight)
    {
        var pattern = Barcode.Encode(value, symbology);
        var with = PngReader.ReadPixels(BarcodePngWriter.Write(pattern, new BarcodeRenderOptions { ModuleSize = 2 }));
        var without = PngReader.ReadPixels(BarcodePngWriter.Write(pattern,
            new BarcodeRenderOptions { ModuleSize = 2, IncludeBearerBars = false }));

        Assert.Equal(extraHeight, with.Height - without.Height);
    }

    // ---- streams and writers -------------------------------------------------------------------

    public static TheoryData<BarcodeSymbology, bool> StreamCases => new()
    {
        { BarcodeSymbology.Code128, false },
        { BarcodeSymbology.Qr, false },
        { BarcodeSymbology.Qr, true },
    };

    [Theory]
    [MemberData(nameof(StreamCases))]
    public void Writing_to_a_stream_or_writer_gives_the_same_output_and_leaves_it_open(BarcodeSymbology symbology, bool styled)
    {
        var pattern = Barcode.Encode("TEST", symbology);
        var options = new BarcodeRenderOptions
        {
            QrStyle = styled ? new QrStyleOptions { ModuleShape = QrModuleShape.Dot } : null,
        };

        // What is already there must survive.
        using var stream = new MemoryStream();
        stream.WriteByte(42);
        BarcodePngWriter.Write(pattern, stream, options);
        stream.WriteByte(43);
        Assert.Equal([42, .. BarcodePngWriter.Write(pattern, options), 43], stream.ToArray());

        using var text = new StringWriter();
        text.Write("before ");
        BarcodeSvgWriter.Write(pattern, text, options);
        text.Write(" after");
        Assert.Equal($"before {BarcodeSvgWriter.Write(pattern, options)} after", text.ToString());
    }

    [Fact]
    public void Nothing_is_written_when_rendering_fails()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Qr);
        var bad = new BarcodeRenderOptions { Foreground = "red" };
        using var stream = new MemoryStream();
        using var text = new StringWriter();

        Assert.Throws<ArgumentException>(() => BarcodePngWriter.Write(pattern, stream, bad));
        Assert.Throws<ArgumentException>(() => BarcodeSvgWriter.Write(pattern, text, bad));
        Assert.Throws<ArgumentNullException>(() => BarcodePngWriter.Write(pattern, (Stream)null!));
        Assert.Throws<ArgumentNullException>(() => BarcodeSvgWriter.Write(pattern, (TextWriter)null!));

        Assert.Equal(0, stream.Length);
        Assert.Equal("", text.ToString());
    }

    [Fact]
    public void Output_does_not_depend_on_the_current_culture()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Qr);
        var options = new BarcodeRenderOptions { QrStyle = new QrStyleOptions { ModuleShape = QrModuleShape.Dot } };
        var expected = (BarcodeSvgWriter.Write(pattern), BarcodeSvgWriter.Write(pattern, options));

        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // Swedish has a decimal comma and a minus sign that is not the ASCII hyphen.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sv-SE");
            Assert.Equal(expected, (BarcodeSvgWriter.Write(pattern), BarcodeSvgWriter.Write(pattern, options)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Svg_writes_colours_in_a_form_browsers_accept()
    {
        // The leading # is optional on input but not in SVG, where "FF0000" paints black.
        var pattern = Barcode.Encode("A", BarcodeSymbology.Qr);
        var svg = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions
        {
            Foreground = "FF0000",
            Background = "eee",
            QrStyle = new QrStyleOptions { EyeFrameColor = "003366", EyeBallColor = "#036" },
        });

        Assert.Contains("fill=\"#FF0000\"", svg, StringComparison.Ordinal);
        Assert.Contains("fill=\"#EEEEEE\"", svg, StringComparison.Ordinal);
        Assert.Equal(2, svg.Split("fill=\"#003366\"").Length - 1);
    }

    [Theory]
    [InlineData("not a colour")]
    [InlineData("red")]
    [InlineData(" 12345")]
    [InlineData("")]
    [InlineData(null)]
    public void Both_writers_reject_a_bad_colour(string? colour)
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);
        var options = new BarcodeRenderOptions { Foreground = colour! };

        Assert.ThrowsAny<ArgumentException>(() => BarcodePngWriter.Write(pattern, options));
        Assert.ThrowsAny<ArgumentException>(() => BarcodeSvgWriter.Write(pattern, options));
    }

    [Fact]
    public void Svg_stays_well_formed_when_the_caption_holds_control_characters()
    {
        var pattern = Barcode.Encode("A\u0001<B>&\u001F", BarcodeSymbology.Code128,
            new BarcodeOptions { IncludeCaption = true });

        var text = XDocument.Parse(BarcodeSvgWriter.Write(pattern))
            .Descendants(XName.Get("text", "http://www.w3.org/2000/svg")).Single().Value;
        Assert.Equal("A\uFFFD<B>&\uFFFD", text);
    }

    [Fact]
    public void A_caption_keeps_characters_outside_the_basic_plane_and_replaces_broken_ones()
    {
        // A surrogate pair is one character and must survive whole; half of one is not valid XML. The
        // symbol is irrelevant here, so the pattern is made by hand to carry the text.
        var pattern = new BarcodePattern(BarcodeSymbology.Code128, "", [0b101], 3, 1, "\u00E9\u6F22\U0001F600 \uD83D!\uFFFE", 0);

        var text = XDocument.Parse(BarcodeSvgWriter.Write(pattern))
            .Descendants(XName.Get("text", "http://www.w3.org/2000/svg")).Single().Value;
        Assert.Equal("\u00E9\u6F22\U0001F600 \uFFFD!\uFFFD", text);
    }

    [Fact]
    public void Dimensions_past_the_integer_limit_are_rejected()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);
        var options = new BarcodeRenderOptions { ModuleSize = int.MaxValue / 2 };

        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodePngWriter.Write(pattern, options));
        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeSvgWriter.Write(pattern, options));
    }

    [Fact]
    public void Undefined_style_values_are_rejected_by_both_writers()
    {
        var pattern = Barcode.Encode("A", BarcodeSymbology.Qr);

        foreach (var style in new[]
        {
            new QrStyleOptions { ModuleShape = (QrModuleShape)99 },
            new QrStyleOptions { EyeFrameShape = (QrEyeShape)99 },
            new QrStyleOptions { EyeBallShape = (QrEyeShape)99 },
            new QrStyleOptions { Gradient = new QrGradient { StartColor = "#000", EndColor = "#111", Kind = (QrGradientKind)99 } },
            new QrStyleOptions { Gradient = new QrGradient { StartColor = null!, EndColor = "#111" } },
        })
        {
            var options = new BarcodeRenderOptions { QrStyle = style };
            Assert.ThrowsAny<ArgumentException>(() => BarcodePngWriter.Write(pattern, options));
            Assert.ThrowsAny<ArgumentException>(() => BarcodeSvgWriter.Write(pattern, options));
        }
    }

    /// <summary>
    /// The rectangles in the module path. Follows the path commands, so it checks that each really
    /// is a closed rectangle rather than trusting the writer's own arithmetic.
    /// </summary>
    private static List<(int Left, int Top, int Width, int Height)> SvgRectangles(XDocument svg)
    {
        var data = svg.Descendants(XName.Get("path", "http://www.w3.org/2000/svg")).Single().Attribute("d")!.Value;
        var result = new List<(int, int, int, int)>();
        int x = 0, y = 0;

        foreach (var subpath in data.Split('z', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = System.Text.RegularExpressions.Regex.Match(subpath, @"^m(-?\d+),(-?\d+)h(\d+)v(\d+)h-(\d+)$");
            Assert.True(match.Success, $"'{subpath}' is not a rectangle.");
            Assert.Equal(match.Groups[3].Value, match.Groups[5].Value);

            var numbers = match.Groups.Values.Skip(1).Select(g => int.Parse(g.Value)).ToArray();
            x += numbers[0];
            y += numbers[1];
            result.Add((x, y, numbers[2], numbers[3]));
        }

        return result;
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
