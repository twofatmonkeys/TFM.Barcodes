using System.Globalization;
using System.Text;

namespace TFM.Barcodes;

/// <summary>
/// Renders a pattern as SVG. Vector output, so it stays sharp at any size - which is what a printed
/// barcode wants. A styled QR symbol's logo is embedded as the PNG it was given.
/// </summary>
public static class BarcodeSvgWriter
{
    /// <summary>Renders the pattern as a standalone SVG document.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    /// <exception cref="ArgumentException">An option is out of range or not a valid colour.</exception>
    public static string Write(BarcodePattern pattern, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        return Render(pattern, options).ToString();
    }

    /// <summary>
    /// Renders the pattern as an SVG document and writes it to a text writer, which is left open.
    /// Nothing is written if rendering fails. There is no XML declaration, so either encode the text
    /// as UTF-8 or say otherwise in one of your own.
    /// </summary>
    /// <remarks>
    /// The write is synchronous, which an ASP.NET Core response body refuses by default. Send the
    /// string from the other overload there.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> or <paramref name="output"/> is null.</exception>
    /// <exception cref="ArgumentException">An option is out of range or not a valid colour.</exception>
    public static void Write(BarcodePattern pattern, TextWriter output, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(output);

        output.Write(Render(pattern, options));
    }

    private static StringBuilder Render(BarcodePattern pattern, BarcodeRenderOptions? options)
    {
        var o = options ?? BarcodeRenderOptions.Default;
        o.Validate();

        if (o.QrStyle is { IsDefaultLook: false } && pattern.Symbology == BarcodeSymbology.Qr)
            return RenderStyled(pattern, o);

        var layout = new BarcodeLayout(pattern, o);
        var svg = new StringBuilder(1024);

        AppendHeader(svg, layout);
        AppendBackground(svg, layout, o);

        // Without crispEdges, a renderer blurs any bar that does not land on whole pixels. It goes on
        // this element alone, so the caption still gets smooth text.
        svg.Append("<path shape-rendering=\"crispEdges\" fill=\"").Append(HexColor.Normalise(o.Foreground))
           .Append("\" d=\"");
        AppendModules(svg, pattern, layout);
        svg.Append("\"/>");

        AppendCaption(svg, layout, o, pattern);

        return svg.Append("</svg>");
    }

    /// <summary>
    /// One closed rectangle for each horizontal run of dark modules. Each starts relative to the one
    /// before, which keeps the numbers short.
    /// </summary>
    private static void AppendModules(StringBuilder svg, BarcodePattern pattern, BarcodeLayout layout)
    {
        var path = new RectanglePath(svg);

        if (layout.BearerBarHeight > 0)
        {
            path.Add(0, layout.QuietZone, layout.Width, layout.BearerBarHeight);
            path.Add(0, layout.BarsTop + layout.RowHeight, layout.Width, layout.BearerBarHeight);
        }

        for (var row = 0; row < pattern.RowCount; row++)
        {
            var modules = pattern.Row(row);
            var position = 0;
            while (ModuleBits.NextRun(modules, position, out var first, out var length))
            {
                path.Add(layout.QuietZone + (first * layout.Module), layout.BarsTop + (row * layout.RowHeight),
                    length * layout.Module, layout.RowHeight);
                position = first + length;
            }
        }
    }

    private struct RectanglePath(StringBuilder svg)
    {
        private int _x;
        private int _y;

        public void Add(int x, int y, int width, int height)
        {
            // Closing a rectangle returns to its start, so the next move is from there. The first is
            // from the origin.
            svg.Append('m');
            svg.AppendNumber(x - _x);
            svg.Append(',');
            svg.AppendNumber(y - _y);
            svg.Append('h');
            svg.AppendNumber(width);
            svg.Append('v');
            svg.AppendNumber(height);
            svg.Append("h-");
            svg.AppendNumber(width);
            svg.Append('z');
            _x = x;
            _y = y;
        }
    }

    // ---- Styled QR rendering ---------------------------------------------------------------

    private static StringBuilder RenderStyled(BarcodePattern pattern, BarcodeRenderOptions o)
    {
        var styled = new QrStyledLayout(pattern, o);
        var layout = styled.Base;
        var style = styled.Style;
        var svg = new StringBuilder(4096);

        AppendHeader(svg, layout);

        var paint = HexColor.Normalise(o.Foreground);
        if (style.Gradient is { } gradient)
        {
            var id = GradientId(gradient, layout.Width, layout.SymbolHeight);
            AppendGradientDefs(svg, styled, gradient, id);
            paint = "url(#" + id + ")";
        }

        AppendBackground(svg, layout, o);

        svg.Append("<path fill=\"").Append(paint).Append("\" d=\"");
        AppendDataModules(svg, styled);
        svg.Append("\"/>");

        AppendEyes(svg, styled, paint);

        if (styled.LogoRect is { } logo)
        {
            svg.Append("<image x=\"").AppendNumber(logo.X)
               .Append("\" y=\"").AppendNumber(logo.Y)
               .Append("\" width=\"").AppendNumber(logo.Side)
               .Append("\" height=\"").AppendNumber(logo.Side)
               .Append("\" preserveAspectRatio=\"xMidYMid meet\" href=\"data:image/png;base64,")
               .Append(Convert.ToBase64String(style.Logo!.Png))
               .Append("\"/>");
        }

        AppendCaption(svg, layout, o, pattern);

        return svg.Append("</svg>");
    }

    private static void AppendDataModules(StringBuilder svg, QrStyledLayout styled)
    {
        var m = styled.Module;

        switch (styled.Style.ModuleShape)
        {
            case QrModuleShape.Square:
                foreach (var (c0, c1, row) in styled.DarkDataRuns())
                    AppendRoundedRect(svg, styled.X(c0), styled.Y(row), (c1 - c0 + 1) * m, m, 0, 0, 0, 0);
                break;

            case QrModuleShape.Rounded:
                var radius = styled.Radius;
                foreach (var (c0, c1, row) in styled.DarkDataRuns())
                {
                    for (var column = c0; column <= c1; column++)
                        AppendRoundedRect(svg, styled.X(column), styled.Y(row), m, m, radius, radius, radius, radius);
                }
                break;

            case QrModuleShape.Dot:
                foreach (var (c0, c1, row) in styled.DarkDataRuns())
                {
                    for (var column = c0; column <= c1; column++)
                        AppendCircle(svg, styled.X(column) + (m / 2.0), styled.Y(row) + (m / 2.0), styled.DotRadius);
                }
                break;

            case QrModuleShape.Connected:
                AppendConnectedModules(svg, styled);
                break;
        }
    }

    private static void AppendConnectedModules(StringBuilder svg, QrStyledLayout styled)
    {
        var m = styled.Module;
        var radius = styled.Radius;

        // Pass 1: each horizontal run as a rectangle whose four corners round only where both
        // edge neighbours are light, so ink stays flush wherever modules touch.
        foreach (var (c0, c1, row) in styled.DarkDataRuns())
        {
            var (nw, ne, se, sw) = styled.RunCorners(c0, c1, row);
            AppendRoundedRect(svg, styled.X(c0), styled.Y(row), (c1 - c0 + 1) * m, m,
                nw ? radius : 0, ne ? radius : 0, se ? radius : 0, sw ? radius : 0);
        }

        if (radius <= 0)
            return;

        // Pass 2: concave fillets - little webs in the light cells that turn stair-step inner
        // corners into smooth curves.
        for (var row = 0; row < styled.Size; row++)
        {
            for (var column = 0; column < styled.Size; column++)
            {
                double x0 = styled.X(column), y0 = styled.Y(row);
                double x1 = x0 + m, y1 = y0 + m;

                if (styled.HasConcaveFillet(column, row, QrCorner.NW))
                    AppendFillet(svg, x0, y0, x0 + radius, y0, x0, y0 + radius, radius);
                if (styled.HasConcaveFillet(column, row, QrCorner.NE))
                    AppendFillet(svg, x1, y0, x1, y0 + radius, x1 - radius, y0, radius);
                if (styled.HasConcaveFillet(column, row, QrCorner.SE))
                    AppendFillet(svg, x1, y1, x1 - radius, y1, x1, y1 - radius, radius);
                if (styled.HasConcaveFillet(column, row, QrCorner.SW))
                    AppendFillet(svg, x0, y1, x0, y1 - radius, x0 + radius, y1, radius);
            }
        }
    }

    private static void AppendEyes(StringBuilder svg, QrStyledLayout styled, string paint)
    {
        var m = styled.Module;
        var style = styled.Style;

        var framePaint = style.EyeFrameColor is null ? paint : HexColor.Normalise(style.EyeFrameColor);
        var ballPaint = style.EyeBallColor is null ? paint : HexColor.Normalise(style.EyeBallColor);

        // The frame is an outer shape with an inner hole; evenodd cuts the hole regardless of
        // subpath winding.
        svg.Append("<path fill-rule=\"evenodd\" fill=\"").Append(framePaint).Append("\" d=\"");
        foreach (var (column, row) in styled.EyeOrigins())
        {
            double ex = styled.X(column), ey = styled.Y(row);
            AppendEyeShape(svg, style.EyeFrameShape, style.CornerRadius, ex, ey, 7 * m);
            AppendEyeShape(svg, style.EyeFrameShape, style.CornerRadius, ex + m, ey + m, 5 * m);
        }
        svg.Append("\"/>");

        svg.Append("<path fill=\"").Append(ballPaint).Append("\" d=\"");
        foreach (var (column, row) in styled.EyeOrigins())
        {
            AppendEyeShape(svg, style.EyeBallShape, style.CornerRadius,
                styled.X(column) + (2 * m), styled.Y(row) + (2 * m), 3 * m);
        }
        svg.Append("\"/>");
    }

    private static void AppendEyeShape(StringBuilder svg, QrEyeShape shape, double cornerRadius,
        double x, double y, double side)
    {
        switch (shape)
        {
            case QrEyeShape.Square:
                AppendRoundedRect(svg, x, y, side, side, 0, 0, 0, 0);
                break;

            case QrEyeShape.Rounded:
                // Radius scales with each ring's own side so the three rings stay concentric.
                var radius = Math.Min(side * cornerRadius, side / 2);
                AppendRoundedRect(svg, x, y, side, side, radius, radius, radius, radius);
                break;

            case QrEyeShape.Circle:
                AppendCircle(svg, x + (side / 2), y + (side / 2), side / 2);
                break;
        }
    }

    /// <summary>
    /// One clockwise subpath for a rectangle with an independent radius per corner. A radius of
    /// zero leaves that corner square.
    /// </summary>
    private static void AppendRoundedRect(StringBuilder svg, double x, double y, double w, double h,
        double nw, double ne, double se, double sw)
    {
        svg.Append('M').AppendNumber(x + nw).Append(',').AppendNumber(y)
           .Append('H').AppendNumber(x + w - ne);
        if (ne > 0)
            AppendArc(svg, ne, sweep: 1, ne, ne);

        svg.Append('V').AppendNumber(y + h - se);
        if (se > 0)
            AppendArc(svg, se, sweep: 1, -se, se);

        svg.Append('H').AppendNumber(x + sw);
        if (sw > 0)
            AppendArc(svg, sw, sweep: 1, -sw, -sw);

        svg.Append('V').AppendNumber(y + nw);
        if (nw > 0)
            AppendArc(svg, nw, sweep: 1, nw, -nw);

        svg.Append('Z');
    }

    private static void AppendCircle(StringBuilder svg, double cx, double cy, double r)
    {
        svg.Append('M').AppendNumber(cx + r).Append(',').AppendNumber(cy)
           .Append('A').AppendNumber(r).Append(',').AppendNumber(r).Append(" 0 1 1 ")
           .AppendNumber(cx - r).Append(',').AppendNumber(cy)
           .Append('A').AppendNumber(r).Append(',').AppendNumber(r).Append(" 0 1 1 ")
           .AppendNumber(cx + r).Append(',').AppendNumber(cy)
           .Append('Z');
    }

    /// <summary>
    /// A concave fillet wedge: from the cell corner, a straight edge to each arm, joined by an
    /// arc that bows back towards the corner (sweep 0, counterclockwise).
    /// </summary>
    private static void AppendFillet(StringBuilder svg, double cornerX, double cornerY,
        double armX, double armY, double endX, double endY, double radius)
    {
        svg.Append('M').AppendNumber(cornerX).Append(',').AppendNumber(cornerY)
           .Append('L').AppendNumber(armX).Append(',').AppendNumber(armY)
           .Append('A').AppendNumber(radius).Append(',').AppendNumber(radius).Append(" 0 0 0 ")
           .AppendNumber(endX).Append(',').AppendNumber(endY)
           .Append('Z');
    }

    private static void AppendArc(StringBuilder svg, double radius, int sweep, double dx, double dy)
    {
        svg.Append('a').AppendNumber(radius).Append(',').AppendNumber(radius)
           .Append(" 0 0 ").Append(sweep).Append(' ')
           .AppendNumber(dx).Append(',').AppendNumber(dy);
    }

    private static void AppendGradientDefs(StringBuilder svg, QrStyledLayout styled, QrGradient gradient, string id)
    {
        svg.Append("<defs>");

        if (styled.LinearGradientLine is { } line)
        {
            svg.Append("<linearGradient id=\"").Append(id)
               .Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"").AppendNumber(line.X1)
               .Append("\" y1=\"").AppendNumber(line.Y1)
               .Append("\" x2=\"").AppendNumber(line.X2)
               .Append("\" y2=\"").AppendNumber(line.Y2).Append("\">");
            AppendStops(svg, gradient);
            svg.Append("</linearGradient>");
        }
        else if (styled.RadialGradient is { } radial)
        {
            svg.Append("<radialGradient id=\"").Append(id)
               .Append("\" gradientUnits=\"userSpaceOnUse\" cx=\"").AppendNumber(radial.Cx)
               .Append("\" cy=\"").AppendNumber(radial.Cy)
               .Append("\" r=\"").AppendNumber(radial.R).Append("\">");
            AppendStops(svg, gradient);
            svg.Append("</radialGradient>");
        }

        svg.Append("</defs>");
    }

    private static void AppendStops(StringBuilder svg, QrGradient gradient)
    {
        svg.Append("<stop offset=\"0\" stop-color=\"").Append(HexColor.Normalise(gradient.StartColor))
           .Append("\"/><stop offset=\"1\" stop-color=\"").Append(HexColor.Normalise(gradient.EndColor))
           .Append("\"/>");
    }

    /// <summary>
    /// A deterministic id from the gradient's parameters, so two different symbols inlined into
    /// the same page cannot collide onto the wrong gradient.
    /// </summary>
    private static string GradientId(QrGradient gradient, int width, int height)
    {
        var key = FormattableString.Invariant(
            $"{gradient.Kind}|{gradient.StartColor}|{gradient.EndColor}|{gradient.AngleDegrees}|{width}|{height}");

        // FNV-1a, 32 bit.
        var hash = 2166136261u;
        foreach (var ch in key)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        return "tfm-fg-" + hash.ToString("x8", CultureInfo.InvariantCulture);
    }

    // ---- Shared fragments ------------------------------------------------------------------

    private static void AppendHeader(StringBuilder svg, BarcodeLayout layout)
    {
        svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\" width=\"")
           .AppendNumber(layout.Width).Append("\" height=\"").AppendNumber(layout.Height)
           .Append("\" viewBox=\"0 0 ").AppendNumber(layout.Width).Append(' ')
           .AppendNumber(layout.Height).Append("\">");
    }

    private static void AppendBackground(StringBuilder svg, BarcodeLayout layout, BarcodeRenderOptions o)
    {
        if (o.Background is not null)
        {
            svg.Append("<rect width=\"").AppendNumber(layout.Width)
               .Append("\" height=\"").AppendNumber(layout.Height)
               .Append("\" fill=\"").Append(HexColor.Normalise(o.Background)).Append("\"/>");
        }
    }

    private static void AppendCaption(StringBuilder svg, BarcodeLayout layout, BarcodeRenderOptions o,
        BarcodePattern pattern)
    {
        if (!layout.HasCaption)
            return;

        // The caption is centred under the symbol and sized to the caption band, so it scales
        // with the barcode rather than needing its own configuration.
        svg.Append("<text x=\"").AppendNumber(layout.Width / 2)
           .Append("\" y=\"").AppendNumber(layout.CaptionBaseline)
           .Append("\" text-anchor=\"middle\" font-family=\"monospace\" font-size=\"")
           .AppendNumber(layout.CaptionFontSize)
           .Append("\" fill=\"").Append(HexColor.Normalise(o.Foreground)).Append("\">");
        AppendEscaped(svg, pattern.Caption!);
        svg.Append("</text>");
    }

    /// <summary>
    /// Appends text escaped for an XML document. A character XML forbids even as an escape - most
    /// control characters, and half a surrogate pair - becomes U+FFFD, so one odd character in a
    /// caption cannot make the whole image unreadable.
    /// </summary>
    private static void AppendEscaped(StringBuilder svg, string value)
    {
        Span<char> pair = stackalloc char[2];
        foreach (var rune in value.EnumerateRunes())   // yields U+FFFD for half a pair
        {
            _ = rune.Value switch
            {
                '&' => svg.Append("&amp;"),
                '<' => svg.Append("&lt;"),
                '>' => svg.Append("&gt;"),
                '"' => svg.Append("&quot;"),
                '\t' or '\n' or '\r' => svg.Append((char)rune.Value),
                < 0x20 or 0xFFFE or 0xFFFF => svg.Append('\uFFFD'),
                _ => svg.Append(pair[..rune.EncodeToUtf16(pair)]),
            };
        }
    }
}

/// <summary>Number formatting that does not allocate a string for each of the thousands in a path.</summary>
file static class SvgNumbers
{
    /// <summary>Appends a number to at most two decimal places, whatever the current culture.</summary>
    public static StringBuilder AppendNumber(this StringBuilder svg, double value)
    {
        // Hundredths, rounded the way "0.##" rounds. .NET takes many times longer over that format than
        // over an integer, so it is left with only the numbers this cannot be sure of: huge ones, and
        // those so close to a half that scaling could have tipped them over.
        var scaled = Math.Abs(value) * 100;
        var hundredths = Math.Round(scaled);
        if (!(scaled < int.MaxValue) || Math.Abs(scaled - hundredths) > 0.499999)
            return svg.Append(value.ToString("0.##", CultureInfo.InvariantCulture));

        var (whole, fraction) = Math.DivRem((int)hundredths, 100);
        if (value < 0 && hundredths > 0)
            svg.Append('-');

        Span<char> digits = stackalloc char[10];
        whole.TryFormat(digits, out var length, provider: CultureInfo.InvariantCulture);
        svg.Append(digits[..length]);

        if (fraction == 0)
            return svg;

        svg.Append('.').Append((char)('0' + (fraction / 10)));
        return fraction % 10 == 0 ? svg : svg.Append((char)('0' + (fraction % 10)));
    }
}
