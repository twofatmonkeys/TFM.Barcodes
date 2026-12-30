namespace TFM.Barcodes.Tests;

/// <summary>
/// The shared styled-QR geometry: module classification, the connected-corner rules, knockout and
/// gradient maths. Both writers consume <see cref="QrStyledLayout"/>, so proving it here proves
/// them both.
/// </summary>
public class QrStyleGeometryTests
{
    private const int HandmadeSize = 21;

    /// <summary>
    /// A hand-built 21x21 "QR" with dark modules only where the test puts them - kept to the
    /// centre of the grid, well away from where the classifier stamps the three eyes.
    /// </summary>
    private static BarcodePattern Handmade(params (int Column, int Row)[] dark)
    {
        var rows = new ulong[HandmadeSize];   // under 64 columns, so one word a row
        foreach (var (column, row) in dark)
            rows[row] |= 1UL << column;

        return new BarcodePattern(BarcodeSymbology.Qr, "handmade", rows, HandmadeSize, HandmadeSize, null, 4);
    }

    private static QrStyledLayout Layout(BarcodePattern pattern, QrStyleOptions? style = null, int moduleSize = 4) =>
        new(pattern, new BarcodeRenderOptions
        {
            ModuleSize = moduleSize,
            QrStyle = style ?? new QrStyleOptions { ModuleShape = QrModuleShape.Connected },
        });

    private static int FilletCount(QrStyledLayout layout)
    {
        var count = 0;
        for (var row = 0; row < layout.Size; row++)
        {
            for (var column = 0; column < layout.Size; column++)
            {
                foreach (var corner in new[] { QrCorner.NW, QrCorner.NE, QrCorner.SE, QrCorner.SW })
                {
                    if (layout.HasConcaveFillet(column, row, corner))
                        count++;
                }
            }
        }
        return count;
    }

    [Theory]
    [InlineData("HELLO")]
    [InlineData("A LONGER VALUE THAT NEEDS A BIGGER SYMBOL, WITH VERSION INFO BITS")]
    public void The_three_eyes_classify_as_frames_and_balls(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr);
        var layout = Layout(pattern);

        var frames = 0;
        var balls = 0;
        for (var row = 0; row < layout.Size; row++)
        {
            for (var column = 0; column < layout.Size; column++)
            {
                if (layout.Kind(column, row) == QrModuleKind.EyeFrame)
                    frames++;
                if (layout.Kind(column, row) == QrModuleKind.EyeBall)
                    balls++;
            }
        }

        // Each eye: a 24-module ring and a 3x3 ball.
        Assert.Equal(3 * 24, frames);
        Assert.Equal(3 * 9, balls);
    }

    [Fact]
    public void Eye_modules_never_appear_in_the_data_pass()
    {
        var pattern = Barcode.Encode("HELLO", BarcodeSymbology.Qr);
        var layout = Layout(pattern);

        foreach (var (originColumn, originRow) in layout.EyeOrigins())
        {
            for (var dy = 0; dy < 7; dy++)
            {
                for (var dx = 0; dx < 7; dx++)
                    Assert.False(layout.IsPaintableDark(originColumn + dx, originRow + dy));
            }
        }
    }

    [Fact]
    public void A_single_module_rounds_all_four_corners_with_no_fillets()
    {
        var layout = Layout(Handmade((10, 10)));

        Assert.True(layout.IsConvexCorner(10, 10, QrCorner.NW));
        Assert.True(layout.IsConvexCorner(10, 10, QrCorner.NE));
        Assert.True(layout.IsConvexCorner(10, 10, QrCorner.SE));
        Assert.True(layout.IsConvexCorner(10, 10, QrCorner.SW));
        Assert.Equal(0, FilletCount(layout));
    }

    [Fact]
    public void A_2x2_block_rounds_only_its_outer_corners_with_no_fillets()
    {
        var layout = Layout(Handmade((10, 10), (11, 10), (10, 11), (11, 11)));

        // Outer corners of the block round.
        Assert.True(layout.IsConvexCorner(10, 10, QrCorner.NW));
        Assert.True(layout.IsConvexCorner(11, 10, QrCorner.NE));
        Assert.True(layout.IsConvexCorner(11, 11, QrCorner.SE));
        Assert.True(layout.IsConvexCorner(10, 11, QrCorner.SW));

        // Corners where modules touch stay square so the ink joins flush.
        Assert.False(layout.IsConvexCorner(10, 10, QrCorner.SE));
        Assert.False(layout.IsConvexCorner(10, 10, QrCorner.NE));
        Assert.False(layout.IsConvexCorner(11, 11, QrCorner.NW));

        Assert.Equal(0, FilletCount(layout));
    }

    [Fact]
    public void An_L_bend_gets_exactly_one_fillet_at_its_inner_corner()
    {
        // Vertical arm (10,10)-(10,11) with a foot at (11,11): the inner corner is the SW corner
        // of the light cell (11,10).
        var layout = Layout(Handmade((10, 10), (10, 11), (11, 11)));

        Assert.True(layout.HasConcaveFillet(11, 10, QrCorner.SW));
        Assert.Equal(1, FilletCount(layout));
    }

    [Fact]
    public void Diagonal_neighbours_do_not_bridge()
    {
        // Two modules touching only corner to corner. A fillet here would connect ink the symbol
        // does not have, so the diagonal-required rule must refuse it.
        var layout = Layout(Handmade((10, 10), (11, 11)));

        Assert.Equal(0, FilletCount(layout));
    }

    [Fact]
    public void Knockout_clears_exactly_the_modules_whose_centres_fall_in_the_padded_box()
    {
        var pattern = Barcode.Encode("KNOCKOUT GEOMETRY TEST VALUE", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });

        var style = new QrStyleOptions
        {
            Logo = new QrLogo { Png = TestLogo.Png(), SizeFraction = 0.25, KnockoutPaddingModules = 1 },
        };
        var layout = Layout(pattern, style);

        var m = layout.Module;
        var side = 0.25 * layout.Size * m;
        var min = layout.Offset + (((layout.Size * m) - side) / 2) - m;
        var max = layout.Offset + (((layout.Size * m) + side) / 2) + m;

        var cleared = 0;
        for (var row = 0; row < layout.Size; row++)
        {
            for (var column = 0; column < layout.Size; column++)
            {
                var kind = layout.Kind(column, row);
                if (kind is QrModuleKind.EyeFrame or QrModuleKind.EyeBall)
                    continue;

                var cx = layout.Offset + ((column + 0.5) * m);
                var cy = layout.Offset + ((row + 0.5) * m);
                var insideBox = cx >= min && cx <= max && cy >= min && cy <= max;

                Assert.Equal(insideBox, kind == QrModuleKind.KnockedOut);
                if (insideBox)
                    cleared++;
            }
        }

        Assert.True(cleared > 0);
    }

    [Fact]
    public void Knockout_off_clears_nothing()
    {
        var pattern = Barcode.Encode("KNOCKOUT GEOMETRY TEST VALUE", BarcodeSymbology.Qr);
        var layout = Layout(pattern, new QrStyleOptions
        {
            Logo = new QrLogo { Png = TestLogo.Png(), Knockout = false },
        });

        for (var row = 0; row < layout.Size; row++)
        {
            for (var column = 0; column < layout.Size; column++)
                Assert.NotEqual(QrModuleKind.KnockedOut, layout.Kind(column, row));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    public void A_linear_gradient_spans_the_canvas_at_any_angle(double angle)
    {
        var pattern = Barcode.Encode("HELLO", BarcodeSymbology.Qr);
        var layout = Layout(pattern, new QrStyleOptions
        {
            Gradient = new QrGradient { StartColor = "#000000", EndColor = "#0000FF", AngleDegrees = angle },
        });

        var (x1, y1, x2, y2) = layout.LinearGradientLine!.Value;
        double w = layout.Base.Width, h = layout.Base.SymbolHeight;

        switch (angle)
        {
            case 0:
                Assert.Equal((0, h / 2, w, h / 2), (x1, y1, x2, y2));
                break;
            case 90:
                Assert.Equal(w / 2, x1, 6);
                Assert.Equal(0, y1, 6);
                Assert.Equal(w / 2, x2, 6);
                Assert.Equal(h, y2, 6);
                break;
            case 45:
                // On a square canvas the 45-degree line runs corner to corner.
                Assert.Equal(0, x1, 6);
                Assert.Equal(0, y1, 6);
                Assert.Equal(w, x2, 6);
                Assert.Equal(h, y2, 6);
                break;
        }
    }

    [Fact]
    public void A_radial_gradient_reaches_the_canvas_corners()
    {
        var pattern = Barcode.Encode("HELLO", BarcodeSymbology.Qr);
        var layout = Layout(pattern, new QrStyleOptions
        {
            Gradient = new QrGradient
            {
                StartColor = "#000000",
                EndColor = "#0000FF",
                Kind = QrGradientKind.Radial,
            },
        });

        var (cx, cy, r) = layout.RadialGradient!.Value;
        double w = layout.Base.Width, h = layout.Base.SymbolHeight;

        Assert.Equal(w / 2, cx, 6);
        Assert.Equal(h / 2, cy, 6);
        Assert.Equal(Math.Sqrt((w * w) + (h * h)) / 2, r, 6);
    }
}
