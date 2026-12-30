namespace TFM.Barcodes.Tests;

/// <summary>
/// The styled PNG path: format selection, anti-aliased shape output checked pixel by pixel, and
/// the guarantee that the classic 1-bit output has not moved a byte.
/// </summary>
public class QrStylePngTests
{
    private static BarcodePattern Qr(string value = "STYLE TEST") =>
        Barcode.Encode(value, BarcodeSymbology.Qr);

    private static BarcodeRenderOptions Options(QrStyleOptions style, int moduleSize = 8, string? background = "#FFFFFF") =>
        new()
        {
            ModuleSize = moduleSize,
            Background = background,
            QrStyle = style,
        };

    private static QrStyledLayout Layout(BarcodePattern pattern, BarcodeRenderOptions options) =>
        new(pattern, options);

    /// <summary>A dark data module whose four edge neighbours are all light.</summary>
    private static (int Column, int Row) IsolatedDarkModule(QrStyledLayout layout)
    {
        foreach (var (c0, c1, row) in layout.DarkDataRuns())
        {
            for (var column = c0; column <= c1; column++)
            {
                if (!layout.IsPaintableDark(column - 1, row) && !layout.IsPaintableDark(column + 1, row)
                    && !layout.IsPaintableDark(column, row - 1) && !layout.IsPaintableDark(column, row + 1))
                    return (column, row);
            }
        }

        throw new InvalidOperationException("No isolated dark module in this symbol - pick another value.");
    }

    [Fact]
    public void A_default_look_style_produces_byte_identical_1bit_output()
    {
        var pattern = Qr();
        var unstyled = BarcodePngWriter.Write(pattern);
        var styled = BarcodePngWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = new QrStyleOptions() });

        Assert.Equal(unstyled, styled);

        var ihdr = PngReader.ReadChunks(styled).Single(c => c.Type == "IHDR").Data;
        Assert.Equal(1, ihdr[8]);
        Assert.Equal(3, ihdr[9]);
    }

    [Fact]
    public void A_flat_coloured_symbol_uses_an_8_bit_palette_and_an_opaque_one_has_no_trns()
    {
        var png = BarcodePngWriter.Write(Qr(), Options(new QrStyleOptions { ModuleShape = QrModuleShape.Rounded }));
        var chunks = PngReader.ReadChunks(png);

        var ihdr = chunks.Single(c => c.Type == "IHDR").Data;
        Assert.Equal(8, ihdr[8]);
        Assert.Equal(3, ihdr[9]);
        Assert.Contains(chunks, c => c.Type == "PLTE");
        Assert.DoesNotContain(chunks, c => c.Type == "tRNS");
    }

    [Fact]
    public void A_gradient_on_an_opaque_background_is_truecolor_rgb_with_no_palette()
    {
        var png = BarcodePngWriter.Write(Qr(), Options(new QrStyleOptions
        {
            Gradient = new QrGradient { StartColor = "#000000", EndColor = "#1A1A6E" },
        }));
        var chunks = PngReader.ReadChunks(png);

        var ihdr = chunks.Single(c => c.Type == "IHDR").Data;
        Assert.Equal(8, ihdr[8]);
        Assert.Equal(2, ihdr[9]);
        Assert.DoesNotContain(chunks, c => c.Type is "PLTE" or "tRNS");
    }

    [Fact]
    public void A_flat_coloured_transparent_symbol_has_transparency_in_its_palette()
    {
        var png = BarcodePngWriter.Write(Qr(),
            Options(new QrStyleOptions { ModuleShape = QrModuleShape.Rounded }, background: null));

        Assert.Equal(3, PngReader.ReadChunks(png)[0].Data[9]);
        var pixels = PngReader.ReadRgba(png);
        Assert.Equal(0, pixels[0, 0].A);

        // Ink at full strength, and edges between the two.
        var alphas = new HashSet<byte>();
        for (var y = 0; y < pixels.Height; y++)
        {
            for (var x = 0; x < pixels.Width; x++)
                alphas.Add(pixels[x, y].A);
        }
        Assert.Contains((byte)255, alphas);
        Assert.True(alphas.Count > 2, "The rounded corners should be partly transparent.");
    }

    [Fact]
    public void A_gradient_on_a_transparent_background_is_truecolor_rgba()
    {
        var png = BarcodePngWriter.Write(Qr(), Options(new QrStyleOptions
        {
            Gradient = new QrGradient { StartColor = "#000000", EndColor = "#1A1A6E" },
        }, background: null));
        var chunks = PngReader.ReadChunks(png);

        var ihdr = chunks.Single(c => c.Type == "IHDR").Data;
        Assert.Equal(8, ihdr[8]);
        Assert.Equal(6, ihdr[9]);
        Assert.DoesNotContain(chunks, c => c.Type is "PLTE" or "tRNS");

        // Quiet-zone pixels really are transparent.
        var pixels = PngReader.ReadRgba(png);
        Assert.Equal(0, pixels[0, 0].A);
    }

    [Fact]
    public void A_dot_module_is_ink_at_its_centre_and_background_at_its_corner()
    {
        var pattern = Qr();
        var options = Options(new QrStyleOptions { ModuleShape = QrModuleShape.Dot });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));

        var (column, row) = IsolatedDarkModule(layout);
        var m = layout.Module;

        var centre = pixels[layout.X(column) + (m / 2), layout.Y(row) + (m / 2)];
        Assert.Equal((0, 0, 0), (centre.R, centre.G, centre.B));

        var corner = pixels[layout.X(column), layout.Y(row)];
        Assert.Equal((255, 255, 255), (corner.R, corner.G, corner.B));
    }

    [Fact]
    public void A_rounded_module_loses_its_corner_but_keeps_its_edge()
    {
        var pattern = Qr();
        var options = Options(new QrStyleOptions { ModuleShape = QrModuleShape.Rounded, CornerRadius = 0.5 });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));

        var (column, row) = IsolatedDarkModule(layout);
        var m = layout.Module;

        // With the radius at its 0.5 cap the module corner falls entirely outside the shape.
        var corner = pixels[layout.X(column), layout.Y(row)];
        Assert.Equal((255, 255, 255), (corner.R, corner.G, corner.B));

        // The middle of an edge is on the shape.
        var edge = pixels[layout.X(column) + (m / 2), layout.Y(row)];
        Assert.Equal((0, 0, 0), (edge.R, edge.G, edge.B));
    }

    [Fact]
    public void Connected_modules_join_without_a_seam()
    {
        var pattern = Qr();
        var options = Options(new QrStyleOptions { ModuleShape = QrModuleShape.Connected });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));

        var (c0, c1, row) = layout.DarkDataRuns().First(r => r.C1 > r.C0);
        var m = layout.Module;

        // Walk straight down the shared edge between two joined modules - every pixel is ink.
        var x = layout.X(c0 + 1);
        for (var y = layout.Y(row); y < layout.Y(row) + m; y++)
        {
            var (r, g, b, _) = pixels[x, y];
            Assert.Equal((0, 0, 0), (r, g, b));
        }
    }

    [Fact]
    public void Eye_colours_land_on_the_eyes_and_data_keeps_the_foreground()
    {
        var pattern = Qr();
        var options = Options(new QrStyleOptions
        {
            EyeFrameColor = "#CC0000",
            EyeBallColor = "#0000CC",
        });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));
        var m = layout.Module;

        // Middle of the top edge of the top-left eye frame.
        var frame = pixels[layout.X(3) + (m / 2), layout.Y(0) + (m / 2)];
        Assert.Equal((204, 0, 0), (frame.R, frame.G, frame.B));

        // Centre of the top-left eye ball.
        var ball = pixels[layout.X(3) + (m / 2), layout.Y(3) + (m / 2)];
        Assert.Equal((0, 0, 204), (ball.R, ball.G, ball.B));

        // Any dark data module stays plain foreground.
        var (c0, _, row) = layout.DarkDataRuns().First();
        var data = pixels[layout.X(c0) + (m / 2), layout.Y(row) + (m / 2)];
        Assert.Equal((0, 0, 0), (data.R, data.G, data.B));
    }

    [Fact]
    public void A_linear_gradient_runs_from_its_start_colour_to_its_end_colour()
    {
        var pattern = Qr();
        var options = Options(new QrStyleOptions
        {
            Gradient = new QrGradient { StartColor = "#000000", EndColor = "#0000FF", AngleDegrees = 0 },
        });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));
        var m = layout.Module;

        // With no explicit eye colours the eyes take the gradient too, and the top-left and
        // top-right eyes sit at opposite ends of a left-to-right sweep.
        var left = pixels[layout.X(0) + (m / 2), layout.Y(3) + (m / 2)];
        var right = pixels[layout.X(layout.Size - 1) + (m / 2), layout.Y(3) + (m / 2)];

        Assert.Equal((0, 0), (left.R, left.G));
        Assert.Equal((0, 0), (right.R, right.G));
        Assert.True(left.B < 80, $"Left edge should be near the start colour but had blue {left.B}.");
        Assert.True(right.B > 175, $"Right edge should be near the end colour but had blue {right.B}.");
    }

    [Fact]
    public void Knockout_leaves_clean_background_around_the_logo()
    {
        var pattern = Barcode.Encode("KNOCKOUT PIXEL TEST VALUE", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });
        var options = Options(new QrStyleOptions
        {
            Logo = new QrLogo { Png = TestLogo.Png(), SizeFraction = 0.2, KnockoutPaddingModules = 2 },
        });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));

        // Find a knocked-out module whose centre lies outside the logo image box - it sits in the
        // padding ring, so nothing may be drawn there.
        var box = layout.LogoRect!.Value;
        var found = false;
        for (var row = 0; row < layout.Size && !found; row++)
        {
            for (var column = 0; column < layout.Size && !found; column++)
            {
                if (layout.Kind(column, row) != QrModuleKind.KnockedOut || !pattern[column, row])
                    continue;

                var cx = layout.X(column) + (layout.Module / 2);
                var cy = layout.Y(row) + (layout.Module / 2);
                if (cx >= box.X && cx <= box.X + box.Side && cy >= box.Y && cy <= box.Y + box.Side)
                    continue;

                var pixel = pixels[cx, cy];
                Assert.Equal((255, 255, 255), (pixel.R, pixel.G, pixel.B));
                found = true;
            }
        }

        Assert.True(found, "Expected at least one formerly dark module in the knockout padding ring.");
    }

    [Fact]
    public void The_logo_is_composited_over_the_centre()
    {
        var pattern = Barcode.Encode("LOGO COMPOSITE TEST", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });
        var options = Options(new QrStyleOptions
        {
            Logo = new QrLogo { Png = TestLogo.Png() },
        });
        var layout = Layout(pattern, options);
        var pixels = PngReader.ReadRgba(BarcodePngWriter.Write(pattern, options));

        // The logo fixture is a purple-on-white QR; the canvas centre must show logo pixels, and
        // sampling a small grid across the box must find its purple ink.
        var box = layout.LogoRect!.Value;
        var sawLogoInk = false;
        for (var t = 0.1; t < 1 && !sawLogoInk; t += 0.05)
        {
            var pixel = pixels[(int)(box.X + (box.Side * t)), (int)(box.Y + (box.Side * t))];
            sawLogoInk = pixel.R is > 80 and < 130 && pixel.B > 130;
        }

        Assert.True(sawLogoInk, "Expected to find the logo's purple ink inside the logo box.");
    }

    [Fact]
    public void Checkerboard_shrinks_to_its_exact_mean()
    {
        // 2x2 black and white checkerboard, fully opaque, boxed down to a single pixel.
        byte[] rgba =
        [
            0, 0, 0, 255, 255, 255, 255, 255,
            255, 255, 255, 255, 0, 0, 0, 255,
        ];

        var result = QrStyleRasterizer.Resample(rgba, 2, 2, 1, 1);

        Assert.Equal(128, result[0]);
        Assert.Equal(128, result[1]);
        Assert.Equal(128, result[2]);
        Assert.Equal(255, result[3]);
    }

    [Fact]
    public void Transparent_black_does_not_darken_a_downscale()
    {
        // A fully transparent black pixel next to an opaque white one. Straight-alpha filtering
        // would average the colours to grey; premultiplied filtering must keep the white white.
        byte[] rgba =
        [
            0, 0, 0, 0, 255, 255, 255, 255,
        ];

        var result = QrStyleRasterizer.Resample(rgba, 2, 1, 1, 1);

        Assert.Equal(255, result[0]);
        Assert.Equal(255, result[1]);
        Assert.Equal(255, result[2]);
        Assert.Equal(128, result[3]);
    }
}
