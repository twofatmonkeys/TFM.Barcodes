using System.Runtime.InteropServices;

namespace TFM.Barcodes;

/// <summary>One pixel, in the byte order PNG stores.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly record struct Rgba(byte R, byte G, byte B, byte A);

/// <summary>
/// Renders a styled QR symbol as rows of straight-alpha pixels. Shapes are drawn by 4x4
/// supersampling - sixteen inside-or-outside tests per pixel - so edges come out anti-aliased.
/// </summary>
/// <remarks>
/// Every module of one shape is the same picture, so each distinct shape is sampled once and then
/// copied into place. That leaves one byte a pixel saying what is there and how much of the pixel it
/// covers. The byte doubles as an index into <see cref="Palette"/>, which is all a PNG needs unless
/// there is a gradient or a logo; then the colours are worked out a row at a time.
/// </remarks>
internal sealed class QrStyleRasterizer
{
    /// <summary>How many of a pixel's sixteen samples are inside a shape.</summary>
    private const byte FullCoverage = 16;

    // A coverage byte holds the sample count in its low five bits and what was drawn above them. No
    // two shapes share a pixel, so one of each is enough.
    private const byte DataClass = 0;
    private const byte EyeFrameClass = 1 << 5;
    private const byte EyeBallClass = 2 << 5;
    private const byte ClassMask = 3 << 5;

    private readonly QrStyledLayout _styled;
    private readonly BarcodeLayout _layout;
    private readonly byte[] _coverage;

    private readonly Rgba _background;
    private readonly Rgba _foreground;

    private readonly Rgba[] _flat = new Rgba[3 << 5];
    private readonly GradientPaint? _gradient;
    private readonly bool _gradientFrames;
    private readonly bool _gradientBalls;

    private readonly CaptionRasterizer? _caption;
    private readonly PlacedLogo? _logo;

    /// <exception cref="ArgumentOutOfRangeException">The image is too large to rasterise.</exception>
    public QrStyleRasterizer(BarcodePattern pattern, BarcodeRenderOptions options)
    {
        _styled = new QrStyledLayout(pattern, options);
        _layout = _styled.Base;

        if ((long)Width * _layout.SymbolHeight > Array.MaxLength)
            throw new ArgumentOutOfRangeException(nameof(options.ModuleSize), options.ModuleSize,
                $"A styled image of {Width} x {Height} pixels is too large to draw.");

        var style = _styled.Style;
        IsOpaque = options.Background is not null;
        _background = options.Background is null ? default : Opaque(options.Background);
        _foreground = Opaque(options.Foreground);

        _flat[0] = _background;
        FillFlatColours(DataClass, _foreground);
        FillFlatColours(EyeFrameClass, style.EyeFrameColor is null ? _foreground : Opaque(style.EyeFrameColor));
        FillFlatColours(EyeBallClass, style.EyeBallColor is null ? _foreground : Opaque(style.EyeBallColor));

        if (style.Gradient is not null)
        {
            _gradient = new GradientPaint(_styled, style.Gradient);
            _gradientFrames = style.EyeFrameColor is null;
            _gradientBalls = style.EyeBallColor is null;
        }

        if (_layout.HasCaption)
            _caption = new CaptionRasterizer(_layout, pattern.Caption!);
        if (style.Logo is { } logo)
            _logo = PlacedLogo.Create(_styled, logo);

        _coverage = new byte[Width * _layout.SymbolHeight];
        DrawDataModules();
        DrawEyes();
    }

    public int Width => _layout.Width;

    public int Height => _layout.Height;

    /// <summary>True when every pixel has full alpha.</summary>
    public bool IsOpaque { get; }

    /// <summary>True when every pixel is in <see cref="Palette"/>.</summary>
    public bool HasFlatColours => _gradient is null && _logo is null;

    /// <summary>
    /// The finished pixel for every coverage byte that takes a flat colour. A few entries are never
    /// used.
    /// </summary>
    public ReadOnlySpan<Rgba> Palette => _flat;

    // ---- Shapes ------------------------------------------------------------------------------

    private void DrawDataModules()
    {
        var m = _styled.Module;
        var radius = _styled.Radius;

        switch (_styled.Style.ModuleShape)
        {
            case QrModuleShape.Square:
                foreach (var (c0, c1, row) in _styled.DarkDataRuns())
                {
                    var width = (c1 - c0 + 1) * m;
                    for (var y = 0; y < m; y++)
                        _coverage.AsSpan(((_styled.Y(row) + y) * Width) + _styled.X(c0), width).Fill(FullCoverage);
                }
                break;

            case QrModuleShape.Rounded:
                StampEveryModule(Sample(m, DataClass, (u, v) => InRoundedRect(u, v, m, m, radius, radius, radius, radius)));
                break;

            case QrModuleShape.Dot:
                var dotRadius = _styled.DotRadius;
                StampEveryModule(Sample(m, DataClass, (u, v) => Dist2(u, v, m / 2.0, m / 2.0) <= dotRadius * dotRadius));
                break;

            case QrModuleShape.Connected:
                DrawConnected();
                break;
        }
    }

    private void StampEveryModule(byte[] stamp)
    {
        foreach (var (c0, c1, row) in _styled.DarkDataRuns())
        {
            for (var column = c0; column <= c1; column++)
                Stamp(stamp, _styled.Module, _styled.X(column), _styled.Y(row));
        }
    }

    private void DrawConnected()
    {
        // One stamp for each combination of rounded corners, and one for each combination of fillets,
        // sampled the first time it is needed.
        var modules = new byte[]?[16];
        var fillets = new byte[]?[16];
        var m = _styled.Module;
        var radius = _styled.Radius;

        for (var row = 0; row < _styled.Size; row++)
        {
            for (var column = 0; column < _styled.Size; column++)
            {
                byte[] stamp;
                if (_styled.IsPaintableDark(column, row))
                {
                    var corners = Corners(column, row, _styled.IsConvexCorner);
                    stamp = modules[corners] ??= Sample(m, DataClass, (u, v) => InRoundedRect(u, v, m, m,
                        (corners & 1) != 0 ? radius : 0, (corners & 2) != 0 ? radius : 0,
                        (corners & 4) != 0 ? radius : 0, (corners & 8) != 0 ? radius : 0));
                }
                else
                {
                    // Concave fillets in the light cells, mirroring the SVG writer's second pass.
                    var corners = radius > 0 ? Corners(column, row, _styled.HasConcaveFillet) : 0;
                    if (corners == 0)
                        continue;

                    stamp = fillets[corners] ??= Sample(m, DataClass, (u, v) => InFillets(u, v, m, radius, corners), convex: false);
                }

                Stamp(stamp, m, _styled.X(column), _styled.Y(row));
            }
        }
    }

    /// <summary>One bit for each corner that satisfies the rule, in <see cref="QrCorner"/> order.</summary>
    private static int Corners(int column, int row, Func<int, int, QrCorner, bool> rule) =>
        (rule(column, row, QrCorner.NW) ? 1 : 0)
        | (rule(column, row, QrCorner.NE) ? 2 : 0)
        | (rule(column, row, QrCorner.SE) ? 4 : 0)
        | (rule(column, row, QrCorner.SW) ? 8 : 0);

    private void DrawEyes()
    {
        var m = _styled.Module;
        var style = _styled.Style;

        // The frame is one continuous ring over the whole 7x7 box - a shape, not 24 modules. The hole
        // lies entirely within the outer shape, so its samples can simply be taken away.
        var frame = Sample(7 * m, EyeFrameClass, EyeShapePredicate(style.EyeFrameShape, style.CornerRadius, 7.0 * m));
        var hole = Sample(5 * m, DataClass, EyeShapePredicate(style.EyeFrameShape, style.CornerRadius, 5.0 * m));
        for (var i = 0; i < hole.Length; i++)
        {
            ref var pixel = ref frame[(((i / (5 * m)) + m) * 7 * m) + (i % (5 * m)) + m];
            pixel = pixel == (EyeFrameClass | hole[i]) ? (byte)0 : (byte)(pixel - hole[i]);
        }

        var ball = Sample(3 * m, EyeBallClass, EyeShapePredicate(style.EyeBallShape, style.CornerRadius, 3.0 * m));

        foreach (var (column, row) in _styled.EyeOrigins())
        {
            // The ball goes second: the frame's stamp is blank where the ball sits.
            Stamp(frame, 7 * m, _styled.X(column), _styled.Y(row));
            Stamp(ball, 3 * m, _styled.X(column + 2), _styled.Y(row + 2));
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

    /// <summary>
    /// The little webs that turn a stair-step inner corner into a curve: inside the corner's square,
    /// but outside the circle that rounds it.
    /// </summary>
    private static bool InFillets(double u, double v, double side, double radius, int corners) =>
        ((corners & 1) != 0 && u <= radius && v <= radius && Dist2(u, v, radius, radius) >= radius * radius)
        || ((corners & 2) != 0 && u >= side - radius && v <= radius && Dist2(u, v, side - radius, radius) >= radius * radius)
        || ((corners & 4) != 0 && u >= side - radius && v >= side - radius && Dist2(u, v, side - radius, side - radius) >= radius * radius)
        || ((corners & 8) != 0 && u <= radius && v >= side - radius && Dist2(u, v, radius, side - radius) >= radius * radius);

    private static double Dist2(double u, double v, double cx, double cy) =>
        ((u - cx) * (u - cx)) + ((v - cy) * (v - cy));

    // ---- Sampling ----------------------------------------------------------------------------

    /// <summary>
    /// Supersamples one square shape into a stamp of coverage bytes. When a shape is convex, a pixel
    /// whose four outermost samples are inside it must be covered completely, which saves testing
    /// most of the pixels of a large shape sixteen times.
    /// </summary>
    private static byte[] Sample(int size, byte cls, Func<double, double, bool> inside, bool convex = true)
    {
        var stamp = new byte[size * size];
        for (var i = 0; i < stamp.Length; i++)
        {
            var (y, x) = Math.DivRem(i, size);
            if (convex && inside(x + 0.125, y + 0.125) && inside(x + 0.875, y + 0.125)
                && inside(x + 0.125, y + 0.875) && inside(x + 0.875, y + 0.875))
            {
                stamp[i] = (byte)(FullCoverage | cls);
                continue;
            }

            var count = 0;
            for (var sy = 0; sy < 4; sy++)
            {
                var v = y + ((sy + 0.5) / 4);
                for (var sx = 0; sx < 4; sx++)
                {
                    if (inside(x + ((sx + 0.5) / 4), v))
                        count++;
                }
            }

            if (count > 0)
                stamp[i] = (byte)(count | cls);
        }
        return stamp;
    }

    private void Stamp(byte[] stamp, int size, int x, int y)
    {
        for (var row = 0; row < size; row++)
            stamp.AsSpan(row * size, size).CopyTo(_coverage.AsSpan(((y + row) * Width) + x));
    }

    // ---- Colour ------------------------------------------------------------------------------

    /// <summary>Draws one row as indexes into <see cref="Palette"/>, onto a row of zeroes.</summary>
    public void DrawPalettedRow(int y, Span<byte> row)
    {
        if (y < _layout.SymbolHeight)
        {
            _coverage.AsSpan(y * Width, Width).CopyTo(row);
            return;
        }

        var column = 0;
        while (_caption is not null && _caption.NextRunAt(y, ref column, out var x, out var width))
            row.Slice(x, width).Fill(DataClass | FullCoverage);
    }

    /// <summary>Draws one row of the finished image, whatever its colours.</summary>
    public void DrawRow(int y, Span<Rgba> row)
    {
        row.Fill(_background);

        if (y < _layout.SymbolHeight)
            DrawSymbolRow(y, row);

        var column = 0;
        while (_caption is not null && _caption.NextRunAt(y, ref column, out var x, out var width))
            row.Slice(x, width).Fill(_foreground);

        _logo?.DrawRow(y, row);
    }

    private void DrawSymbolRow(int y, Span<Rgba> row)
    {
        var coverage = _coverage.AsSpan(y * Width, Width);
        for (var x = 0; x < coverage.Length; x++)
        {
            var cover = coverage[x];
            if (cover == 0)
                continue;

            var graded = _gradient is not null && (cover & ClassMask) switch
            {
                EyeFrameClass => _gradientFrames,
                EyeBallClass => _gradientBalls,
                _ => true,
            };

            row[x] = graded
                ? Over(_background, _gradient!.At(x + 0.5, y + 0.5), Alpha(cover & ~ClassMask))
                : _flat[cover];
        }
    }

    private void FillFlatColours(byte cls, Rgba colour)
    {
        for (var count = 1; count <= FullCoverage; count++)
            _flat[cls | count] = Over(_background, colour, Alpha(count));
    }

    /// <summary>Sixteen samples make full opacity; round half up on the way to 255ths.</summary>
    private static int Alpha(int count) => ((count * 255) + 8) / FullCoverage;

    private static Rgba Opaque(string colour)
    {
        var (r, g, b) = HexColor.Parse(colour);
        return new Rgba(r, g, b, 255);
    }

    /// <summary>
    /// Straight-alpha source-over with integer round-half-up arithmetic. Takes the colour from
    /// <paramref name="source"/> and the alpha separately.
    /// </summary>
    private static Rgba Over(Rgba under, Rgba source, int alpha)
    {
        if (alpha <= 0)
            return under;
        if (alpha >= 255 || under.A == 0)
            return source with { A = (byte)alpha };

        // Alpha scaled by 255, which keeps everything in integers.
        var below = under.A * (255 - alpha);
        var above = alpha * 255;
        var total = above + below;
        return new Rgba(
            (byte)(((source.R * above) + (under.R * below) + (total / 2)) / total),
            (byte)(((source.G * above) + (under.G * below) + (total / 2)) / total),
            (byte)(((source.B * above) + (under.B * below) + (total / 2)) / total),
            (byte)((total + 127) / 255));
    }

    /// <summary>
    /// The gradient's colour at any point, interpolating the two stops component-wise in sRGB - the
    /// same interpolation SVG uses, so the two writers paint the same picture.
    /// </summary>
    private sealed class GradientPaint(QrStyledLayout styled, QrGradient gradient)
    {
        private readonly (double X1, double Y1, double X2, double Y2)? _line = styled.LinearGradientLine;
        private readonly (double Cx, double Cy, double R)? _radial = styled.RadialGradient;
        private readonly Rgba _start = Opaque(gradient.StartColor);
        private readonly Rgba _end = Opaque(gradient.EndColor);

        public Rgba At(double x, double y)
        {
            double t = 0;
            if (_line is { } line)
            {
                var dx = line.X2 - line.X1;
                var dy = line.Y2 - line.Y1;
                t = (((x - line.X1) * dx) + ((y - line.Y1) * dy)) / ((dx * dx) + (dy * dy));
            }
            else if (_radial is { } radial)
            {
                t = Math.Sqrt(Dist2(x, y, radial.Cx, radial.Cy)) / radial.R;
            }

            t = Math.Clamp(t, 0, 1);
            return new Rgba(
                (byte)Math.Round(_start.R + (t * (_end.R - _start.R))),
                (byte)Math.Round(_start.G + (t * (_end.G - _start.G))),
                (byte)Math.Round(_start.B + (t * (_end.B - _start.B))),
                255);
        }
    }

    // ---- Logo --------------------------------------------------------------------------------

    /// <summary>A logo decoded and scaled to its final size, and where it goes.</summary>
    private sealed record PlacedLogo(byte[] Pixels, int Left, int Top, int Width, int Height)
    {
        public static PlacedLogo Create(QrStyledLayout styled, QrLogo logo)
        {
            var box = styled.LogoRect!.Value;
            var image = PngDecoder.Decode(logo.Png);

            // Fit inside the box, aspect ratio preserved.
            var scale = Math.Min(box.Side / image.Width, box.Side / image.Height);
            var width = Math.Max(1, (int)Math.Round(image.Width * scale));
            var height = Math.Max(1, (int)Math.Round(image.Height * scale));

            return new PlacedLogo(
                Resample(image.Rgba, image.Width, image.Height, width, height),
                (int)Math.Round(box.X + ((box.Side - width) / 2)),
                (int)Math.Round(box.Y + ((box.Side - height) / 2)),
                width, height);
        }

        public void DrawRow(int y, Span<Rgba> row)
        {
            if (y < Top || y >= Top + Height)
                return;

            var source = MemoryMarshal.Cast<byte, Rgba>(Pixels).Slice((y - Top) * Width, Width);
            var target = row.Slice(Left, Width);
            for (var x = 0; x < source.Length; x++)
                target[x] = Over(target[x], source[x], source[x].A);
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

        var shrinking = targetWidth <= sourceWidth && targetHeight <= sourceHeight;
        var source = MemoryMarshal.Cast<byte, Rgba>(rgba);
        var result = new byte[targetWidth * targetHeight * 4];
        Span<double> pixel = stackalloc double[4];

        for (var dy = 0; dy < targetHeight; dy++)
        {
            for (var dx = 0; dx < targetWidth; dx++)
            {
                pixel.Clear();

                if (shrinking)
                    BoxSample(source, sourceWidth, sourceHeight, targetWidth, targetHeight, dx, dy, pixel);
                else
                    BilinearSample(source, sourceWidth, sourceHeight, targetWidth, targetHeight, dx, dy, pixel);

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

    private static void BoxSample(ReadOnlySpan<Rgba> source, int sourceWidth, int sourceHeight,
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

                AddPremultiplied(source[(sy * sourceWidth) + sx], weight, pixel);
                total += weight;
            }
        }

        if (total > 0)
        {
            for (var c = 0; c < 4; c++)
                pixel[c] /= total;
        }
    }

    private static void BilinearSample(ReadOnlySpan<Rgba> source, int sourceWidth, int sourceHeight,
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

        Span<double> top = stackalloc double[4];
        Span<double> bottom = stackalloc double[4];
        top.Clear();
        bottom.Clear();
        AddPremultiplied(source[(y0 * sourceWidth) + x0], 1 - fx, top);
        AddPremultiplied(source[(y0 * sourceWidth) + x1], fx, top);
        AddPremultiplied(source[(y1 * sourceWidth) + x0], 1 - fx, bottom);
        AddPremultiplied(source[(y1 * sourceWidth) + x1], fx, bottom);

        for (var c = 0; c < 4; c++)
            pixel[c] = ((1 - fy) * top[c]) + (fy * bottom[c]);
    }

    /// <summary>Adds a weighted pixel to a running total, normalised to 0..1 and premultiplied.</summary>
    private static void AddPremultiplied(Rgba source, double weight, Span<double> total)
    {
        var alpha = source.A / 255.0;
        total[0] += source.R / 255.0 * alpha * weight;
        total[1] += source.G / 255.0 * alpha * weight;
        total[2] += source.B / 255.0 * alpha * weight;
        total[3] += alpha * weight;
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
