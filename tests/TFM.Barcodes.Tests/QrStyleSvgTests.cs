using System.Globalization;
using System.Xml.Linq;

namespace TFM.Barcodes.Tests;

/// <summary>
/// Structure of styled QR SVG output: subpath counts per shape, gradients, eye styling, logos and
/// the guarantee that unstyled output has not moved.
/// </summary>
public class QrStyleSvgTests
{
    private static readonly XNamespace Ns = "http://www.w3.org/2000/svg";

    private static BarcodePattern Qr(string value = "STYLE TEST") =>
        Barcode.Encode(value, BarcodeSymbology.Qr);

    private static QrStyledLayout Layout(BarcodePattern pattern, QrStyleOptions style) =>
        new(pattern, new BarcodeRenderOptions { QrStyle = style });

    private static (int Runs, int Modules, int Fillets) Counts(QrStyledLayout layout)
    {
        int runs = 0, modules = 0, fillets = 0;
        foreach (var (c0, c1, _) in layout.DarkDataRuns())
        {
            runs++;
            modules += c1 - c0 + 1;
        }

        for (var row = 0; row < layout.Size; row++)
        {
            for (var column = 0; column < layout.Size; column++)
            {
                foreach (var corner in new[] { QrCorner.NW, QrCorner.NE, QrCorner.SE, QrCorner.SW })
                {
                    if (layout.HasConcaveFillet(column, row, corner))
                        fillets++;
                }
            }
        }

        return (runs, modules, fillets);
    }

    private static List<XElement> Paths(string svg) =>
        XDocument.Parse(svg).Descendants(Ns + "path").ToList();

    private static int Subpaths(XElement path) =>
        path.Attribute("d")!.Value.Count(ch => ch == 'M');

    /// <summary>Numbers formatted the way the writer formats them, culture-proof.</summary>
    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    [Fact]
    public void A_default_look_style_produces_the_exact_unstyled_output()
    {
        var pattern = Qr();
        var unstyled = BarcodeSvgWriter.Write(pattern);
        var styled = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = new QrStyleOptions() });

        Assert.Equal(unstyled, styled);
    }

    [Fact]
    public void A_style_on_a_linear_symbology_changes_nothing()
    {
        var pattern = Barcode.Encode("STYLE", BarcodeSymbology.Code128);
        var style = new QrStyleOptions { ModuleShape = QrModuleShape.Connected, EyeFrameColor = "#FF0000" };

        Assert.Equal(
            BarcodeSvgWriter.Write(pattern),
            BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style }));
    }

    [Theory]
    [InlineData(QrModuleShape.Square)]
    [InlineData(QrModuleShape.Rounded)]
    [InlineData(QrModuleShape.Dot)]
    [InlineData(QrModuleShape.Connected)]
    public void Styled_output_is_well_formed_xml(QrModuleShape shape)
    {
        var style = new QrStyleOptions { ModuleShape = shape, EyeFrameShape = QrEyeShape.Circle };
        var svg = BarcodeSvgWriter.Write(Qr(), new BarcodeRenderOptions { QrStyle = style });

        var document = XDocument.Parse(svg);
        Assert.Equal("svg", document.Root!.Name.LocalName);
    }

    [Fact]
    public void Square_data_modules_emit_one_subpath_per_run_and_eyes_ride_separately()
    {
        var pattern = Qr();
        var style = new QrStyleOptions { EyeFrameShape = QrEyeShape.Circle };
        var svg = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style });

        var paths = Paths(svg);
        Assert.Equal(3, paths.Count);

        var (runs, _, _) = Counts(Layout(pattern, style));
        Assert.Equal(runs, Subpaths(paths[0]));

        // Frame path: outer plus hole per eye. Ball path: one per eye.
        Assert.Equal("evenodd", paths[1].Attribute("fill-rule")!.Value);
        Assert.Equal(6, Subpaths(paths[1]));
        Assert.Equal(3, Subpaths(paths[2]));
    }

    [Theory]
    [InlineData(QrModuleShape.Rounded)]
    [InlineData(QrModuleShape.Dot)]
    public void Independent_module_shapes_emit_one_subpath_per_dark_module(QrModuleShape shape)
    {
        var pattern = Qr();
        var style = new QrStyleOptions { ModuleShape = shape };
        var svg = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style });

        var (_, modules, _) = Counts(Layout(pattern, style));
        Assert.Equal(modules, Subpaths(Paths(svg)[0]));
    }

    [Fact]
    public void Dot_subpaths_are_two_arc_circles()
    {
        var style = new QrStyleOptions { ModuleShape = QrModuleShape.Dot };
        var svg = BarcodeSvgWriter.Write(Qr(), new BarcodeRenderOptions { QrStyle = style });

        var d = Paths(svg)[0].Attribute("d")!.Value;
        Assert.Equal(2 * d.Count(ch => ch == 'M'), d.Count(ch => ch == 'A'));
    }

    [Fact]
    public void Connected_emits_run_outlines_plus_fillets()
    {
        var pattern = Qr();
        var style = new QrStyleOptions { ModuleShape = QrModuleShape.Connected };
        var svg = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style });

        var (runs, _, fillets) = Counts(Layout(pattern, style));
        Assert.True(fillets > 0);
        Assert.Equal(runs + fillets, Subpaths(Paths(svg)[0]));
    }

    [Fact]
    public void A_linear_gradient_is_defined_in_user_space_and_referenced_by_the_data_path()
    {
        var pattern = Qr();
        var style = new QrStyleOptions
        {
            Gradient = new QrGradient { StartColor = "#102030", EndColor = "#405060" },
        };
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style }));

        var gradient = svg.Descendants(Ns + "linearGradient").Single();
        Assert.Equal("userSpaceOnUse", gradient.Attribute("gradientUnits")!.Value);

        var layout = Layout(pattern, style);
        var (x1, y1, x2, y2) = layout.LinearGradientLine!.Value;
        Assert.Equal(N(x1), gradient.Attribute("x1")!.Value);
        Assert.Equal(N(y1), gradient.Attribute("y1")!.Value);
        Assert.Equal(N(x2), gradient.Attribute("x2")!.Value);
        Assert.Equal(N(y2), gradient.Attribute("y2")!.Value);

        var stops = gradient.Elements(Ns + "stop").ToList();
        Assert.Equal("#102030", stops[0].Attribute("stop-color")!.Value);
        Assert.Equal("#405060", stops[1].Attribute("stop-color")!.Value);

        var id = gradient.Attribute("id")!.Value;
        var dataPath = svg.Descendants(Ns + "path").First();
        Assert.Equal($"url(#{id})", dataPath.Attribute("fill")!.Value);
    }

    [Fact]
    public void A_radial_gradient_carries_the_shared_centre_and_radius()
    {
        var pattern = Qr();
        var style = new QrStyleOptions
        {
            Gradient = new QrGradient
            {
                StartColor = "#000000",
                EndColor = "#0000FF",
                Kind = QrGradientKind.Radial,
            },
        };
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style }));

        var gradient = svg.Descendants(Ns + "radialGradient").Single();
        var (cx, cy, r) = Layout(pattern, style).RadialGradient!.Value;
        Assert.Equal(N(cx), gradient.Attribute("cx")!.Value);
        Assert.Equal(N(cy), gradient.Attribute("cy")!.Value);
        Assert.Equal(N(r), gradient.Attribute("r")!.Value);
    }

    [Fact]
    public void Different_gradients_get_different_ids()
    {
        var pattern = Qr();

        static string IdOf(string svg) =>
            XDocument.Parse(svg).Descendants(Ns + "linearGradient").Single().Attribute("id")!.Value;

        var first = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions
        {
            QrStyle = new QrStyleOptions { Gradient = new QrGradient { StartColor = "#000000", EndColor = "#FF0000" } },
        });
        var second = BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions
        {
            QrStyle = new QrStyleOptions { Gradient = new QrGradient { StartColor = "#000000", EndColor = "#00FF00" } },
        });

        Assert.NotEqual(IdOf(first), IdOf(second));
    }

    [Fact]
    public void Eye_colours_land_on_the_eye_paths_and_nowhere_else()
    {
        var style = new QrStyleOptions { EyeFrameColor = "#AA0000", EyeBallColor = "#0000AA" };
        var svg = BarcodeSvgWriter.Write(Qr(), new BarcodeRenderOptions { QrStyle = style });

        var paths = Paths(svg);
        Assert.Equal("#000000", paths[0].Attribute("fill")!.Value);
        Assert.Equal("#AA0000", paths[1].Attribute("fill")!.Value);
        Assert.Equal("#0000AA", paths[2].Attribute("fill")!.Value);
    }

    [Fact]
    public void Unset_eye_colours_fall_back_to_the_foreground()
    {
        var style = new QrStyleOptions { EyeFrameShape = QrEyeShape.Rounded };
        var svg = BarcodeSvgWriter.Write(Qr(), new BarcodeRenderOptions
        {
            Foreground = "#112233",
            QrStyle = style,
        });

        foreach (var path in Paths(svg))
            Assert.Equal("#112233", path.Attribute("fill")!.Value);
    }

    [Fact]
    public void The_logo_is_embedded_as_a_data_uri_that_round_trips()
    {
        var pattern = Qr("LOGO ROUND TRIP");
        var logoBytes = TestLogo.Png();
        var style = new QrStyleOptions { Logo = new QrLogo { Png = logoBytes } };
        var svg = XDocument.Parse(BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions { QrStyle = style }));

        var image = svg.Descendants(Ns + "image").Single();
        var href = image.Attribute("href")!.Value;
        Assert.StartsWith("data:image/png;base64,", href);
        Assert.Equal(logoBytes, Convert.FromBase64String(href["data:image/png;base64,".Length..]));

        var (x, y, side) = Layout(pattern, style).LogoRect!.Value;
        Assert.Equal(N(x), image.Attribute("x")!.Value);
        Assert.Equal(N(y), image.Attribute("y")!.Value);
        Assert.Equal(N(side), image.Attribute("width")!.Value);
    }

    [Fact]
    public void Knockout_removes_data_subpaths_under_the_logo()
    {
        var pattern = Qr("KNOCKOUT SUBPATHS");

        static int DataSubpaths(BarcodePattern pattern, bool knockout) =>
            Subpaths(Paths(BarcodeSvgWriter.Write(pattern, new BarcodeRenderOptions
            {
                QrStyle = new QrStyleOptions
                {
                    Logo = new QrLogo { Png = TestLogo.Png(), Knockout = knockout },
                },
            }))[0]);

        Assert.True(DataSubpaths(pattern, knockout: true) < DataSubpaths(pattern, knockout: false));
    }

    [Theory]
    [InlineData(0.6, 0.85, 0.2)]
    [InlineData(0.35, 0.4, 0.2)]
    [InlineData(0.35, 0.85, 0.35)]
    public void Out_of_range_style_numbers_are_rejected(double radius, double dotScale, double logoFraction)
    {
        var options = new BarcodeRenderOptions
        {
            QrStyle = new QrStyleOptions
            {
                CornerRadius = radius,
                DotScale = dotScale,
                Logo = new QrLogo { Png = TestLogo.Png(), SizeFraction = logoFraction },
            },
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => BarcodeSvgWriter.Write(Qr(), options));
    }

    [Fact]
    public void Bad_style_colours_are_rejected()
    {
        var options = new BarcodeRenderOptions
        {
            QrStyle = new QrStyleOptions { EyeFrameColor = "not-a-colour" },
        };

        Assert.Throws<ArgumentException>(() => BarcodeSvgWriter.Write(Qr(), options));
    }

    [Fact]
    public void Non_png_logo_bytes_are_rejected()
    {
        var options = new BarcodeRenderOptions
        {
            QrStyle = new QrStyleOptions { Logo = new QrLogo { Png = [1, 2, 3, 4, 5, 6, 7, 8, 9] } },
        };

        Assert.Throws<ArgumentException>(() => BarcodeSvgWriter.Write(Qr(), options));
    }
}
