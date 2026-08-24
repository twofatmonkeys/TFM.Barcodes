using System.Globalization;
using System.Text;

namespace TFM.Barcodes;

/// <summary>
/// Renders a pattern as SVG. Vector output, so it stays sharp at any size - which is what a printed
/// barcode wants.
/// </summary>
public static class BarcodeSvgWriter
{
    /// <summary>Renders the pattern as a standalone SVG document.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    public static string Write(BarcodePattern pattern, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var o = options ?? BarcodeRenderOptions.Default;
        o.Validate();

        if (o.QrStyle is { IsDefaultLook: false } && pattern.Symbology == BarcodeSymbology.Qr)
            return WriteStyled(pattern, o);

        var layout = new BarcodeLayout(pattern, o);
        var svg = new StringBuilder();

        AppendHeader(svg, layout);
        AppendBackground(svg, layout, o);

        svg.Append("<g fill=\"").Append(Escape(o.Foreground)).Append("\">");

        // One rect per horizontal run of dark modules rather than per module - a Code 128 symbol
        // drops from ~700 rects to ~60, and the output is identical.
        foreach (var run in layout.DarkRuns())
        {
            svg.Append("<rect x=\"").Append(Number(run.X))
               .Append("\" y=\"").Append(Number(run.Y))
               .Append("\" width=\"").Append(Number(run.Width))
               .Append("\" height=\"").Append(Number(run.Height))
               .Append("\"/>");
        }

        svg.Append("</g>");

        AppendCaption(svg, layout, o, pattern);

        svg.Append("</svg>");
        return svg.ToString();
    }

    // ---- Styled QR rendering ---------------------------------------------------------------

    private static string WriteStyled(BarcodePattern pattern, BarcodeRenderOptions o)
    {
        var styled = new QrStyledLayout(pattern, o);
        var layout = styled.Base;
        var style = styled.Style;
        var svg = new StringBuilder();

        AppendHeader(svg, layout);

        var paint = Escape(o.Foreground);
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
            svg.Append("<image x=\"").Append(Number(logo.X))
               .Append("\" y=\"").Append(Number(logo.Y))
               .Append("\" width=\"").Append(Number(logo.Side))
               .Append("\" height=\"").Append(Number(logo.Side))
               .Append("\" preserveAspectRatio=\"xMidYMid meet\" href=\"data:image/png;base64,")
               .Append(Convert.ToBase64String(style.Logo!.Png))
               .Append("\"/>");
        }

        AppendCaption(svg, layout, o, pattern);

        svg.Append("</svg>");
        return svg.ToString();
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

        var framePaint = style.EyeFrameColor is null ? paint : Escape(style.EyeFrameColor);
        var ballPaint = style.EyeBallColor is null ? paint : Escape(style.EyeBallColor);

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
        svg.Append('M').Append(Number(x + nw)).Append(',').Append(Number(y))
           .Append('H').Append(Number(x + w - ne));
        if (ne > 0)
            AppendArc(svg, ne, sweep: 1, ne, ne);

        svg.Append('V').Append(Number(y + h - se));
        if (se > 0)
            AppendArc(svg, se, sweep: 1, -se, se);

        svg.Append('H').Append(Number(x + sw));
        if (sw > 0)
            AppendArc(svg, sw, sweep: 1, -sw, -sw);

        svg.Append('V').Append(Number(y + nw));
        if (nw > 0)
            AppendArc(svg, nw, sweep: 1, nw, -nw);

        svg.Append('Z');
    }

    private static void AppendCircle(StringBuilder svg, double cx, double cy, double r)
    {
        svg.Append('M').Append(Number(cx + r)).Append(',').Append(Number(cy))
           .Append('A').Append(Number(r)).Append(',').Append(Number(r)).Append(" 0 1 1 ")
           .Append(Number(cx - r)).Append(',').Append(Number(cy))
           .Append('A').Append(Number(r)).Append(',').Append(Number(r)).Append(" 0 1 1 ")
           .Append(Number(cx + r)).Append(',').Append(Number(cy))
           .Append('Z');
    }

    /// <summary>
    /// A concave fillet wedge: from the cell corner, a straight edge to each arm, joined by an
    /// arc that bows back towards the corner (sweep 0, counterclockwise).
    /// </summary>
    private static void AppendFillet(StringBuilder svg, double cornerX, double cornerY,
        double armX, double armY, double endX, double endY, double radius)
    {
        svg.Append('M').Append(Number(cornerX)).Append(',').Append(Number(cornerY))
           .Append('L').Append(Number(armX)).Append(',').Append(Number(armY))
           .Append('A').Append(Number(radius)).Append(',').Append(Number(radius)).Append(" 0 0 0 ")
           .Append(Number(endX)).Append(',').Append(Number(endY))
           .Append('Z');
    }

    private static void AppendArc(StringBuilder svg, double radius, int sweep, double dx, double dy)
    {
        svg.Append('a').Append(Number(radius)).Append(',').Append(Number(radius))
           .Append(" 0 0 ").Append(sweep).Append(' ')
           .Append(Number(dx)).Append(',').Append(Number(dy));
    }

    private static void AppendGradientDefs(StringBuilder svg, QrStyledLayout styled, QrGradient gradient, string id)
    {
        svg.Append("<defs>");

        if (styled.LinearGradientLine is { } line)
        {
            svg.Append("<linearGradient id=\"").Append(id)
               .Append("\" gradientUnits=\"userSpaceOnUse\" x1=\"").Append(Number(line.X1))
               .Append("\" y1=\"").Append(Number(line.Y1))
               .Append("\" x2=\"").Append(Number(line.X2))
               .Append("\" y2=\"").Append(Number(line.Y2)).Append("\">");
            AppendStops(svg, gradient);
            svg.Append("</linearGradient>");
        }
        else if (styled.RadialGradient is { } radial)
        {
            svg.Append("<radialGradient id=\"").Append(id)
               .Append("\" gradientUnits=\"userSpaceOnUse\" cx=\"").Append(Number(radial.Cx))
               .Append("\" cy=\"").Append(Number(radial.Cy))
               .Append("\" r=\"").Append(Number(radial.R)).Append("\">");
            AppendStops(svg, gradient);
            svg.Append("</radialGradient>");
        }

        svg.Append("</defs>");
    }

    private static void AppendStops(StringBuilder svg, QrGradient gradient)
    {
        svg.Append("<stop offset=\"0\" stop-color=\"").Append(Escape(gradient.StartColor))
           .Append("\"/><stop offset=\"1\" stop-color=\"").Append(Escape(gradient.EndColor))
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
           .Append(Number(layout.Width)).Append("\" height=\"").Append(Number(layout.Height))
           .Append("\" viewBox=\"0 0 ").Append(Number(layout.Width)).Append(' ')
           .Append(Number(layout.Height)).Append("\">");
    }

    private static void AppendBackground(StringBuilder svg, BarcodeLayout layout, BarcodeRenderOptions o)
    {
        if (o.Background is not null)
        {
            svg.Append("<rect width=\"").Append(Number(layout.Width))
               .Append("\" height=\"").Append(Number(layout.Height))
               .Append("\" fill=\"").Append(Escape(o.Background)).Append("\"/>");
        }
    }

    private static void AppendCaption(StringBuilder svg, BarcodeLayout layout, BarcodeRenderOptions o,
        BarcodePattern pattern)
    {
        if (!layout.HasCaption)
            return;

        // The caption is centred under the symbol and sized to the caption band, so it scales
        // with the barcode rather than needing its own configuration.
        svg.Append("<text x=\"").Append(Number(layout.Width / 2))
           .Append("\" y=\"").Append(Number(layout.CaptionBaseline))
           .Append("\" text-anchor=\"middle\" font-family=\"monospace\" font-size=\"")
           .Append(Number(layout.CaptionFontSize))
           .Append("\" fill=\"").Append(Escape(o.Foreground)).Append("\">")
           .Append(Escape(pattern.Caption!))
           .Append("</text>");
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Escape(string value) => value
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);
}
