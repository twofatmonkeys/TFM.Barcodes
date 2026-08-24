namespace TFM.Barcodes;

/// <summary>What a QR module is, once styling has had its say.</summary>
internal enum QrModuleKind : byte
{
    Light,
    DataDark,
    EyeFrame,
    EyeBall,
    KnockedOut,
}

/// <summary>A corner of a module cell.</summary>
internal enum QrCorner : byte
{
    NW,
    NE,
    SE,
    SW,
}

/// <summary>
/// Style-aware geometry for a QR symbol - which module plays which role, where corners round,
/// where the logo sits, and how a gradient spans the canvas. The single source of truth for every
/// styling decision, consumed by both writers so the SVG and the PNG cannot drift apart.
/// </summary>
internal sealed class QrStyledLayout
{
    private readonly QrModuleKind[] _kinds;

    public QrStyledLayout(BarcodePattern pattern, BarcodeRenderOptions options)
    {
        Base = new BarcodeLayout(pattern, options);
        Style = options.QrStyle ?? throw new ArgumentException("A styled layout needs QrStyle set.", nameof(options));
        Size = pattern.ModuleCount;
        Module = options.ModuleSize;
        Offset = (options.IncludeQuietZone ? pattern.QuietZoneModules : 0) * Module;

        _kinds = Classify(pattern);
    }

    public BarcodeLayout Base { get; }

    public QrStyleOptions Style { get; }

    /// <summary>Modules per side.</summary>
    public int Size { get; }

    /// <summary>Device units per module.</summary>
    public int Module { get; }

    /// <summary>Quiet zone thickness in device units.</summary>
    public int Offset { get; }

    /// <summary>Corner radius in device units.</summary>
    public double Radius => Style.CornerRadius * Module;

    /// <summary>Dot radius in device units.</summary>
    public double DotRadius => Style.DotScale * Module / 2;

    public int X(int column) => Offset + (column * Module);

    public int Y(int row) => Offset + (row * Module);

    public QrModuleKind Kind(int column, int row) => _kinds[(row * Size) + column];

    /// <summary>
    /// True for a dark module the general data pass paints. Eyes are excluded - they get their
    /// own styled drawing - and so are knocked-out modules and anything out of bounds.
    /// </summary>
    public bool IsPaintableDark(int column, int row) =>
        column >= 0 && column < Size && row >= 0 && row < Size
        && _kinds[(row * Size) + column] == QrModuleKind.DataDark;

    /// <summary>
    /// Whether a dark module's corner rounds convexly in the Connected shape: it does when both
    /// edge neighbours meeting at that corner are light, so ink stays flush wherever modules touch.
    /// </summary>
    public bool IsConvexCorner(int column, int row, QrCorner corner)
    {
        var (dc, dr) = CornerDirection(corner);
        return !IsPaintableDark(column + dc, row) && !IsPaintableDark(column, row + dr);
    }

    /// <summary>
    /// Whether a light cell carries a concave fillet at a corner: it does when both edge
    /// neighbours and the diagonal neighbour at that corner are all dark. Requiring the diagonal
    /// stops a fillet from bridging two modules that only touch corner to corner, which would
    /// change the symbol's topology.
    /// </summary>
    public bool HasConcaveFillet(int column, int row, QrCorner corner)
    {
        if (IsPaintableDark(column, row))
            return false;

        var (dc, dr) = CornerDirection(corner);
        return IsPaintableDark(column + dc, row)
            && IsPaintableDark(column, row + dr)
            && IsPaintableDark(column + dc, row + dr);
    }

    private static (int Dc, int Dr) CornerDirection(QrCorner corner) => corner switch
    {
        QrCorner.NW => (-1, -1),
        QrCorner.NE => (1, -1),
        QrCorner.SE => (1, 1),
        _ => (-1, 1),
    };

    /// <summary>Maximal horizontal runs of paintable dark modules, in reading order.</summary>
    public IEnumerable<(int C0, int C1, int Row)> DarkDataRuns()
    {
        for (var row = 0; row < Size; row++)
        {
            var column = 0;
            while (column < Size)
            {
                if (!IsPaintableDark(column, row))
                {
                    column++;
                    continue;
                }

                var end = column;
                while (end + 1 < Size && IsPaintableDark(end + 1, row))
                    end++;

                yield return (column, end, row);
                column = end + 1;
            }
        }
    }

    /// <summary>
    /// Which corners of a run's bounding box round convexly. Interior corners of a run always
    /// have a dark horizontal neighbour, so collapsing the per-module rule to run ends loses
    /// nothing.
    /// </summary>
    public (bool NW, bool NE, bool SE, bool SW) RunCorners(int c0, int c1, int row) => (
        IsConvexCorner(c0, row, QrCorner.NW),
        IsConvexCorner(c1, row, QrCorner.NE),
        IsConvexCorner(c1, row, QrCorner.SE),
        IsConvexCorner(c0, row, QrCorner.SW));

    /// <summary>Top-left module coordinate of each of the three finder patterns.</summary>
    public IEnumerable<(int Column, int Row)> EyeOrigins()
    {
        yield return (0, 0);
        yield return (Size - 7, 0);
        yield return (0, Size - 7);
    }

    /// <summary>
    /// The centred square the logo occupies, in device units, or null when there is no logo.
    /// The drawn image fits inside it with its aspect ratio preserved.
    /// </summary>
    public (double X, double Y, double Side)? LogoRect
    {
        get
        {
            if (Style.Logo is not { } logo)
                return null;

            var side = logo.SizeFraction * Size * Module;
            return (
                Offset + ((Size * Module) - side) / 2,
                Offset + ((Size * Module) - side) / 2,
                side);
        }
    }

    /// <summary>
    /// Endpoints of a linear gradient, spanning the canvas exactly at the configured angle.
    /// Null unless a linear gradient is configured.
    /// </summary>
    public (double X1, double Y1, double X2, double Y2)? LinearGradientLine
    {
        get
        {
            if (Style.Gradient is not { Kind: QrGradientKind.Linear } gradient)
                return null;

            double w = Base.Width, h = Base.SymbolHeight;
            var (cx, cy) = (w / 2, h / 2);
            var radians = gradient.AngleDegrees * Math.PI / 180;
            var (dx, dy) = (Math.Cos(radians), Math.Sin(radians));

            // Half the canvas's extent along the gradient axis, so the two stops land exactly on
            // the box edges at any angle.
            var half = (Math.Abs(w * dx) + Math.Abs(h * dy)) / 2;

            return (cx - (half * dx), cy - (half * dy), cx + (half * dx), cy + (half * dy));
        }
    }

    /// <summary>
    /// Centre and radius of a radial gradient - the radius reaches the canvas corners so they
    /// land exactly on the end colour. Null unless a radial gradient is configured.
    /// </summary>
    public (double Cx, double Cy, double R)? RadialGradient
    {
        get
        {
            if (Style.Gradient is not { Kind: QrGradientKind.Radial })
                return null;

            double w = Base.Width, h = Base.SymbolHeight;
            return (w / 2, h / 2, Math.Sqrt((w * w) + (h * h)) / 2);
        }
    }

    private QrModuleKind[] Classify(BarcodePattern pattern)
    {
        var kinds = new QrModuleKind[Size * Size];

        for (var row = 0; row < Size; row++)
        {
            for (var column = 0; column < Size; column++)
            {
                if (pattern[column, row])
                    kinds[(row * Size) + column] = QrModuleKind.DataDark;
            }
        }

        if (Style.Logo is { Knockout: true } logo)
        {
            // A module is cleared when its centre falls inside the logo box grown by the padding.
            var side = logo.SizeFraction * Size * Module;
            var pad = logo.KnockoutPaddingModules * Module;
            var min = Offset + (((Size * Module) - side) / 2) - pad;
            var max = Offset + (((Size * Module) + side) / 2) + pad;

            for (var row = 0; row < Size; row++)
            {
                var cy = Offset + ((row + 0.5) * Module);
                if (cy < min || cy > max)
                    continue;

                for (var column = 0; column < Size; column++)
                {
                    var cx = Offset + ((column + 0.5) * Module);
                    if (cx >= min && cx <= max)
                        kinds[(row * Size) + column] = QrModuleKind.KnockedOut;
                }
            }
        }

        // Eyes last, overriding everything, so a knockout can never eat a finder pattern. The
        // ring test matches the encoder's DrawFinder: Chebyshev distance 3 from the centre is the
        // frame, 0 and 1 the ball, 2 the light separator ring.
        foreach (var (originColumn, originRow) in EyeOrigins())
        {
            for (var dy = 0; dy < 7; dy++)
            {
                for (var dx = 0; dx < 7; dx++)
                {
                    var d = Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3));
                    kinds[((originRow + dy) * Size) + originColumn + dx] = d switch
                    {
                        3 => QrModuleKind.EyeFrame,
                        <= 1 => QrModuleKind.EyeBall,
                        _ => QrModuleKind.Light,
                    };
                }
            }
        }

        return kinds;
    }
}
