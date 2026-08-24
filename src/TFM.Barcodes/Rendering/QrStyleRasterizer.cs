namespace TFM.Barcodes;

/// <summary>
/// Renders a styled QR symbol to a straight-alpha RGBA canvas. Shapes are drawn by 4x4
/// supersampling - sixteen inside-or-outside tests per pixel, boolean-OR'd before filtering, so
/// touching shapes union seamlessly and edges come out anti-aliased.
/// </summary>
internal static class QrStyleRasterizer
{
    /// <summary>Renders the full canvas, caption band included.</summary>
    public static (byte[] Rgba, int Width, int Height) Render(BarcodePattern pattern, BarcodeRenderOptions options)
    {
        var styled = new QrStyledLayout(pattern, options);
        var layout = styled.Base;
        int width = layout.Width, height = layout.Height;

        // Coverage counts subsample hits (0 to 16); the class says which colour the pixel takes.
        // Shapes of different classes never overlap, so the class rides along with the coverage.
        var coverage = new byte[width * height];
        var colorClass = new byte[width * height];

        RasterizeDataModules(styled, coverage, colorClass, width, height);
        RasterizeEyes(styled, coverage, colorClass, width, height);

        var rgba = Compose(styled, options, coverage, colorClass, width, height);

        if (layout.HasCaption)
        {
            var (r, g, b) = HexColor.Parse(options.Foreground);
            CaptionRasterizer.Draw(layout, pattern.Caption!, (x, y, size) =>
            {
                for (var py = Math.Max(y, 0); py < Math.Min(y + size, height); py++)
                {
                    for (var px = Math.Max(x, 0); px < Math.Min(x + size, width); px++)
                    {
                        var o = ((py * width) + px) * 4;
                        rgba[o] = r;
                        rgba[o + 1] = g;
                        rgba[o + 2] = b;
                        rgba[o + 3] = 255;
                    }
                }
            });
        }

        if (styled.Style.Logo is { } logo)
            CompositeLogo(styled, logo, rgba, width, height);

        return (rgba, width, height);
    }

    // ---- Module shapes -----------------------------------------------------------------------

    private const byte DataClass = 0;
    private const byte EyeFrameClass = 1;
    private const byte EyeBallClass = 2;

    private static void RasterizeDataModules(QrStyledLayout styled, byte[] coverage, byte[] colorClass,
        int width, int height)
    {
        var m = styled.Module;
        var radius = styled.Radius;

        switch (styled.Style.ModuleShape)
        {
            case QrModuleShape.Square:
                foreach (var (c0, c1, row) in styled.DarkDataRuns())
                    FillRect(coverage, colorClass, width, height, styled.X(c0), styled.Y(row), (c1 - c0 + 1) * m, m, DataClass);
                break;

            case QrModuleShape.Rounded:
                foreach (var (c0, c1, row) in styled.DarkDataRuns())
                {
                    for (var column = c0; column <= c1; column++)
                    {
                        SampleCell(coverage, colorClass, width, height, styled.X(column), styled.Y(row), m, DataClass,
                            (u, v) => InRoundedRect(u, v, m, m, radius, radius, radius, radius));
                    }
                }
                break;

            case QrModuleShape.Dot:
                var dotRadius = styled.DotRadius;
                foreach (var (c0, c1, row) in styled.DarkDataRuns())
                {
                    for (var column = c0; column <= c1; column++)
                    {
                        SampleCell(coverage, colorClass, width, height, styled.X(column), styled.Y(row), m, DataClass,
                            (u, v) => Dist2(u, v, m / 2.0, m / 2.0) <= dotRadius * dotRadius);
                    }
                }
                break;

            case QrModuleShape.Connected:
                RasterizeConnected(styled, coverage, colorClass, width, height);
                break;
        }
    }

    private static void RasterizeConnected(QrStyledLayout styled, byte[] coverage, byte[] colorClass,
        int width, int height)
    {
        var m = styled.Module;
        var radius = styled.Radius;

        foreach (var (c0, c1, row) in styled.DarkDataRuns())
        {
            for (var column = c0; column <= c1; column++)
            {
                var nw = styled.IsConvexCorner(column, row, QrCorner.NW) ? radius : 0;
                var ne = styled.IsConvexCorner(column, row, QrCorner.NE) ? radius : 0;
                var se = styled.IsConvexCorner(column, row, QrCorner.SE) ? radius : 0;
                var sw = styled.IsConvexCorner(column, row, QrCorner.SW) ? radius : 0;

                if (nw == 0 && ne == 0 && se == 0 && sw == 0)
                {
                    // Fully flush on every corner - a plain square, no sampling needed.
                    FillRect(coverage, colorClass, width, height, styled.X(column), styled.Y(row), m, m, DataClass);
                    continue;
                }

                SampleCell(coverage, colorClass, width, height, styled.X(column), styled.Y(row), m, DataClass,
                    (u, v) => InRoundedRect(u, v, m, m, nw, ne, se, sw));
            }
        }

        if (radius <= 0)
            return;

        // Concave fillets in the light cells, mirroring the SVG writer's second pass.
        for (var row = 0; row < styled.Size; row++)
        {
            for (var column = 0; column < styled.Size; column++)
            {
                var nw = styled.HasConcaveFillet(column, row, QrCorner.NW);
                var ne = styled.HasConcaveFillet(column, row, QrCorner.NE);
                var se = styled.HasConcaveFillet(column, row, QrCorner.SE);
                var sw = styled.HasConcaveFillet(column, row, QrCorner.SW);

                if (!nw && !ne && !se && !sw)
                    continue;

                SampleCell(coverage, colorClass, width, height, styled.X(column), styled.Y(row), m, DataClass,
                    (u, v) =>
                        (nw && u <= radius && v <= radius && Dist2(u, v, radius, radius) >= radius * radius)
                        || (ne && u >= m - radius && v <= radius && Dist2(u, v, m - radius, radius) >= radius * radius)
                        || (se && u >= m - radius && v >= m - radius && Dist2(u, v, m - radius, m - radius) >= radius * radius)
                        || (sw && u <= radius && v >= m - radius && Dist2(u, v, radius, m - radius) >= radius * radius));
            }
        }
    }

    // ---- Eyes --------------------------------------------------------------------------------

    private static void RasterizeEyes(QrStyledLayout styled, byte[] coverage, byte[] colorClass,
        int width, int height)
    {
        var m = styled.Module;
        var style = styled.Style;

        foreach (var (column, row) in styled.EyeOrigins())
        {
            int ex = styled.X(column), ey = styled.Y(row);

            // The frame is one continuous ring over the whole 7x7 box - a shape, not 24 modules.
            var frameInside = EyeShapePredicate(style.EyeFrameShape, style.CornerRadius, 7.0 * m);
            var holeInside = EyeShapePredicate(style.EyeFrameShape, style.CornerRadius, 5.0 * m);
            SampleCell(coverage, colorClass, width, height, ex, ey, 7 * m, EyeFrameClass,
                (u, v) => frameInside(u, v) && !holeInside(u - m, v - m));

            var ballInside = EyeShapePredicate(style.EyeBallShape, style.CornerRadius, 3.0 * m);
            SampleCell(coverage, colorClass, width, height, ex + (2 * m), ey + (2 * m), 3 * m, EyeBallClass,
                ballInside);
        }
    }

    private static Func<double, double, bool> EyeShapePredicate(QrEyeShape shape, double cornerRadius, double side)
    {
        switch (shape)
        {
            case QrEyeShape.Rounded:
                // Radius scales with each ring's own side so the rings stay concentric.
                var radius = Math.Min(side * cornerRadius, side / 2);
                return (u, v) => InRoundedRect(u, v, side, side, radius, radius, radius, radius);

            case QrEyeShape.Circle:
                var half = side / 2;
                return (u, v) => Dist2(u, v, half, half) <= half * half;

            default:
                return (u, v) => u >= 0 && u <= side && v >= 0 && v <= side;
        }
    }

    // ---- Geometry predicates -----------------------------------------------------------------

    private static bool InRoundedRect(double u, double v, double w, double h,
        double nw, double ne, double se, double sw)
    {
        if (u < 0 || u > w || v < 0 || v > h)
            return false;

        if (nw > 0 && u < nw && v < nw)
            return Dist2(u, v, nw, nw) <= nw * nw;
        if (ne > 0 && u > w - ne && v < ne)
            return Dist2(u, v, w - ne, ne) <= ne * ne;
        if (se > 0 && u > w - se && v > h - se)
            return Dist2(u, v, w - se, h - se) <= se * se;
        if (sw > 0 && u < sw && v > h - sw)
            return Dist2(u, v, sw, h - sw) <= sw * sw;

        return true;
    }

    private static double Dist2(double u, double v, double cx, double cy) =>
        ((u - cx) * (u - cx)) + ((v - cy) * (v - cy));

    // ---- Sampling ----------------------------------------------------------------------------

    /// <summary>
    /// Supersamples one cell: sixteen subsample points per pixel, coverage kept as the maximum so
    /// overlapping passes (which never cross colour classes) cannot fight.
    /// </summary>
    private static void SampleCell(byte[] coverage, byte[] colorClass, int width, int height,
        int x0, int y0, int size, byte cls, Func<double, double, bool> inside)
    {
        var yEnd = Math.Min(y0 + size, height);
        var xEnd = Math.Min(x0 + size, width);

        for (var py = Math.Max(y0, 0); py < yEnd; py++)
        {
            for (var px = Math.Max(x0, 0); px < xEnd; px++)
            {
                var count = 0;
                for (var sy = 0; sy < 4; sy++)
                {
                    var v = py - y0 + ((sy + 0.5) / 4);
                    for (var sx = 0; sx < 4; sx++)
                    {
                        if (inside(px - x0 + ((sx + 0.5) / 4), v))
                            count++;
                    }
                }

                if (count == 0)
                    continue;

                var index = (py * width) + px;
                if (count > coverage[index])
                {
                    coverage[index] = (byte)count;
                    colorClass[index] = cls;
                }
            }
        }
    }

    private static void FillRect(byte[] coverage, byte[] colorClass, int width, int height,
        int x, int y, int w, int h, byte cls)
    {
        var yEnd = Math.Min(y + h, height);
        var xEnd = Math.Min(x + w, width);

        for (var py = Math.Max(y, 0); py < yEnd; py++)
        {
            for (var px = Math.Max(x, 0); px < xEnd; px++)
            {
                var index = (py * width) + px;
                coverage[index] = 16;
                colorClass[index] = cls;
            }
        }
    }

    // ---- Colour and compositing --------------------------------------------------------------

    private static byte[] Compose(QrStyledLayout styled, BarcodeRenderOptions options,
        byte[] coverage, byte[] colorClass, int width, int height)
    {
        var rgba = new byte[width * height * 4];

        if (options.Background is not null)
        {
            var (br, bg, bb) = HexColor.Parse(options.Background);
            for (var i = 0; i < width * height; i++)
            {
                rgba[i * 4] = br;
                rgba[(i * 4) + 1] = bg;
                rgba[(i * 4) + 2] = bb;
                rgba[(i * 4) + 3] = 255;
            }
        }

        var style = styled.Style;
        var foreground = HexColor.Parse(options.Foreground);
        (byte R, byte G, byte B)? frameColor = style.EyeFrameColor is null ? null : HexColor.Parse(style.EyeFrameColor);
        (byte R, byte G, byte B)? ballColor = style.EyeBallColor is null ? null : HexColor.Parse(style.EyeBallColor);

        var gradient = style.Gradient;
        var start = gradient is null ? default : HexColor.Parse(gradient.StartColor);
        var end = gradient is null ? default : HexColor.Parse(gradient.EndColor);
        var line = styled.LinearGradientLine;
        var radial = styled.RadialGradient;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = (y * width) + x;
                var cover = coverage[index];
                if (cover == 0)
                    continue;

                var color = colorClass[index] switch
                {
                    EyeFrameClass when frameColor is { } c => c,
                    EyeBallClass when ballColor is { } c => c,
                    _ when gradient is not null => GradientAt(x + 0.5, y + 0.5, line, radial, start, end),
                    _ => foreground,
                };

                // 16 subsample hits map to full opacity; round half up on the way to 255ths.
                var alpha = ((cover * 255) + 8) / 16;
                Over(rgba, index * 4, color.R, color.G, color.B, alpha);
            }
        }

        return rgba;
    }

    /// <summary>
    /// Colour at a canvas point, interpolating the two stops component-wise in sRGB - the same
    /// interpolation SVG uses, so the two writers paint the same picture.
    /// </summary>
    private static (byte R, byte G, byte B) GradientAt(double x, double y,
        (double X1, double Y1, double X2, double Y2)? line,
        (double Cx, double Cy, double R)? radial,
        (byte R, byte G, byte B) start, (byte R, byte G, byte B) end)
    {
        double t;
        if (line is { } l)
        {
            var dx = l.X2 - l.X1;
            var dy = l.Y2 - l.Y1;
            var lengthSquared = (dx * dx) + (dy * dy);
            t = lengthSquared <= 0 ? 0 : (((x - l.X1) * dx) + ((y - l.Y1) * dy)) / lengthSquared;
        }
        else if (radial is { } r)
        {
            t = r.R <= 0 ? 0 : Math.Sqrt(Dist2(x, y, r.Cx, r.Cy)) / r.R;
        }
        else
        {
            t = 0;
        }

        t = Math.Clamp(t, 0, 1);
        return (
            (byte)Math.Round(start.R + (t * (end.R - start.R))),
            (byte)Math.Round(start.G + (t * (end.G - start.G))),
            (byte)Math.Round(start.B + (t * (end.B - start.B))));
    }

    /// <summary>Straight-alpha source-over with integer round-half-up arithmetic.</summary>
    private static void Over(byte[] rgba, int offset, int r, int g, int b, int a)
    {
        if (a <= 0)
            return;

        int dr = rgba[offset], dg = rgba[offset + 1], db = rgba[offset + 2], da = rgba[offset + 3];

        if (a >= 255 || da == 0)
        {
            rgba[offset] = (byte)r;
            rgba[offset + 1] = (byte)g;
            rgba[offset + 2] = (byte)b;
            rgba[offset + 3] = (byte)Math.Max(a, da == 0 ? 0 : 255);
            return;
        }

        // outA255 is the result alpha scaled by 255, which keeps everything in integers.
        var outA255 = (a * 255) + (da * (255 - a));
        rgba[offset] = (byte)((((r * a * 255) + (dr * da * (255 - a))) + (outA255 / 2)) / outA255);
        rgba[offset + 1] = (byte)((((g * a * 255) + (dg * da * (255 - a))) + (outA255 / 2)) / outA255);
        rgba[offset + 2] = (byte)((((b * a * 255) + (db * da * (255 - a))) + (outA255 / 2)) / outA255);
        rgba[offset + 3] = (byte)((outA255 + 127) / 255);
    }

    // ---- Logo --------------------------------------------------------------------------------

    private static void CompositeLogo(QrStyledLayout styled, QrLogo logo, byte[] rgba, int width, int height)
    {
        var box = styled.LogoRect!.Value;
        var image = PngDecoder.Decode(logo.Png);

        // Fit inside the box, aspect ratio preserved.
        var scale = Math.Min(box.Side / image.Width, box.Side / image.Height);
        var targetWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(image.Height * scale));
        var scaled = Resample(image.Rgba, image.Width, image.Height, targetWidth, targetHeight);

        var left = (int)Math.Round(box.X + ((box.Side - targetWidth) / 2));
        var top = (int)Math.Round(box.Y + ((box.Side - targetHeight) / 2));

        for (var y = 0; y < targetHeight; y++)
        {
            var py = top + y;
            if (py < 0 || py >= height)
                continue;

            for (var x = 0; x < targetWidth; x++)
            {
                var px = left + x;
                if (px < 0 || px >= width)
                    continue;

                var s = ((y * targetWidth) + x) * 4;
                Over(rgba, ((py * width) + px) * 4, scaled[s], scaled[s + 1], scaled[s + 2], scaled[s + 3]);
            }
        }
    }

    /// <summary>
    /// Rescales straight-alpha RGBA: an area-weighted box filter shrinking, bilinear growing.
    /// Filtering happens on premultiplied values so fully transparent pixels cannot bleed their
    /// colour into the edges.
    /// </summary>
    internal static byte[] Resample(byte[] rgba, int sourceWidth, int sourceHeight,
        int targetWidth, int targetHeight)
    {
        if (sourceWidth == targetWidth && sourceHeight == targetHeight)
            return rgba;

        // Premultiply into doubles once, everything normalised to 0..1.
        var premultiplied = new double[sourceWidth * sourceHeight * 4];
        for (var i = 0; i < sourceWidth * sourceHeight; i++)
        {
            var a = rgba[(i * 4) + 3] / 255.0;
            premultiplied[i * 4] = rgba[i * 4] / 255.0 * a;
            premultiplied[(i * 4) + 1] = rgba[(i * 4) + 1] / 255.0 * a;
            premultiplied[(i * 4) + 2] = rgba[(i * 4) + 2] / 255.0 * a;
            premultiplied[(i * 4) + 3] = a;
        }

        var shrinking = targetWidth <= sourceWidth && targetHeight <= sourceHeight;
        var result = new byte[targetWidth * targetHeight * 4];
        Span<double> pixel = stackalloc double[4];

        for (var dy = 0; dy < targetHeight; dy++)
        {
            for (var dx = 0; dx < targetWidth; dx++)
            {
                pixel.Clear();

                if (shrinking)
                    BoxSample(premultiplied, sourceWidth, sourceHeight, targetWidth, targetHeight, dx, dy, pixel);
                else
                    BilinearSample(premultiplied, sourceWidth, sourceHeight, targetWidth, targetHeight, dx, dy, pixel);

                // Un-premultiply back to straight alpha.
                var o = (((dy * targetWidth) + dx) * 4);
                var alpha = pixel[3];
                if (alpha > 0)
                {
                    result[o] = ToByte(pixel[0] / alpha);
                    result[o + 1] = ToByte(pixel[1] / alpha);
                    result[o + 2] = ToByte(pixel[2] / alpha);
                }
                result[o + 3] = ToByte(alpha);
            }
        }

        return result;
    }

    private static void BoxSample(double[] premultiplied, int sourceWidth, int sourceHeight,
        int targetWidth, int targetHeight, int dx, int dy, Span<double> pixel)
    {
        // The destination pixel maps to a source rectangle; every source pixel contributes in
        // proportion to how much of that rectangle it covers.
        var x0 = dx * (double)sourceWidth / targetWidth;
        var x1 = (dx + 1) * (double)sourceWidth / targetWidth;
        var y0 = dy * (double)sourceHeight / targetHeight;
        var y1 = (dy + 1) * (double)sourceHeight / targetHeight;

        var total = 0.0;
        for (var sy = (int)y0; sy < Math.Ceiling(y1) && sy < sourceHeight; sy++)
        {
            var weightY = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
            if (weightY <= 0)
                continue;

            for (var sx = (int)x0; sx < Math.Ceiling(x1) && sx < sourceWidth; sx++)
            {
                var weight = weightY * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                if (weight <= 0)
                    continue;

                var s = ((sy * sourceWidth) + sx) * 4;
                pixel[0] += premultiplied[s] * weight;
                pixel[1] += premultiplied[s + 1] * weight;
                pixel[2] += premultiplied[s + 2] * weight;
                pixel[3] += premultiplied[s + 3] * weight;
                total += weight;
            }
        }

        if (total > 0)
        {
            for (var c = 0; c < 4; c++)
                pixel[c] /= total;
        }
    }

    private static void BilinearSample(double[] premultiplied, int sourceWidth, int sourceHeight,
        int targetWidth, int targetHeight, int dx, int dy, Span<double> pixel)
    {
        var sx = Math.Clamp(((dx + 0.5) * sourceWidth / targetWidth) - 0.5, 0, sourceWidth - 1);
        var sy = Math.Clamp(((dy + 0.5) * sourceHeight / targetHeight) - 0.5, 0, sourceHeight - 1);

        var x0 = (int)sx;
        var y0 = (int)sy;
        var x1 = Math.Min(x0 + 1, sourceWidth - 1);
        var y1 = Math.Min(y0 + 1, sourceHeight - 1);
        var fx = sx - x0;
        var fy = sy - y0;

        for (var c = 0; c < 4; c++)
        {
            var top = ((1 - fx) * premultiplied[(((y0 * sourceWidth) + x0) * 4) + c])
                + (fx * premultiplied[(((y0 * sourceWidth) + x1) * 4) + c]);
            var bottom = ((1 - fx) * premultiplied[(((y1 * sourceWidth) + x0) * 4) + c])
                + (fx * premultiplied[(((y1 * sourceWidth) + x1) * 4) + c]);
            pixel[c] = ((1 - fy) * top) + (fy * bottom);
        }
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
