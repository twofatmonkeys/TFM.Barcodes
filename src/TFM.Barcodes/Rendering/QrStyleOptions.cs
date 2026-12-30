namespace TFM.Barcodes;

/// <summary>How the data modules of a QR symbol are drawn.</summary>
public enum QrModuleShape
{
    /// <summary>Classic full squares. The default, and the safest choice for scanning.</summary>
    Square,

    /// <summary>Each module is an independent square with rounded corners.</summary>
    Rounded,

    /// <summary>Each module is a circle, scaled by <see cref="QrStyleOptions.DotScale"/>.</summary>
    Dot,

    /// <summary>
    /// Adjacent dark modules merge into smooth blobs - outer corners rounded, inner corners
    /// filled with an inverted fillet. The classic styled-QR look.
    /// </summary>
    Connected,
}

/// <summary>Shape of a finder-eye element - the 7x7 frame or the 3x3 ball.</summary>
public enum QrEyeShape
{
    /// <summary>The spec's plain squares.</summary>
    Square,

    /// <summary>Rounded corners, scaled by <see cref="QrStyleOptions.CornerRadius"/>.</summary>
    Rounded,

    /// <summary>A full circle inscribed in the element's box.</summary>
    Circle,
}

/// <summary>Direction of a gradient foreground.</summary>
public enum QrGradientKind
{
    /// <summary>A straight sweep at <see cref="QrGradient.AngleDegrees"/>.</summary>
    Linear,

    /// <summary>Radiates from the centre of the symbol out to its corners.</summary>
    Radial,
}

/// <summary>
/// QR-only styling: module shapes, eye styling, gradient fills and a centre logo. The defaults
/// with every property left alone draw the same picture as no style at all.
/// </summary>
/// <remarks>
/// Styling trades scanner margin for looks. The ranges enforced here keep the symbol readable,
/// but the safest choices are still the defaults, and anything with a logo should be encoded at
/// <see cref="QrErrorCorrection.H"/>.
/// </remarks>
public sealed class QrStyleOptions
{
    /// <summary>Shape of the data modules. Finder eyes are styled separately.</summary>
    public QrModuleShape ModuleShape { get; init; } = QrModuleShape.Square;

    /// <summary>
    /// Corner radius as a fraction of one module, 0 to 0.5. Used by the Rounded and Connected
    /// module shapes, and scales the rounding of Rounded eyes.
    /// </summary>
    public double CornerRadius { get; init; } = 0.35;

    /// <summary>
    /// Dot diameter as a fraction of one module, 0.5 to 1.0. Only used by the Dot shape - below
    /// half a module the dark and light balance drifts enough that readers start losing modules.
    /// </summary>
    public double DotScale { get; init; } = 0.85;

    /// <summary>Shape of the three 7x7 finder frames.</summary>
    public QrEyeShape EyeFrameShape { get; init; } = QrEyeShape.Square;

    /// <summary>Shape of the three 3x3 finder balls.</summary>
    public QrEyeShape EyeBallShape { get; init; } = QrEyeShape.Square;

    /// <summary>
    /// Hex colour for the three eye frames, or null to use the foreground or gradient.
    /// </summary>
    public string? EyeFrameColor { get; init; }

    /// <summary>
    /// Hex colour for the three eye balls, or null to use the foreground or gradient.
    /// </summary>
    public string? EyeBallColor { get; init; }

    /// <summary>Gradient fill for dark modules, replacing the flat foreground. Null for flat.</summary>
    public QrGradient? Gradient { get; init; }

    /// <summary>Centre logo. Null for none.</summary>
    public QrLogo? Logo { get; init; }

    /// <summary>
    /// True when every setting still describes the classic look, in which case the writers take
    /// their plain fast paths and the output is identical to having no style at all.
    /// </summary>
    internal bool IsDefaultLook =>
        ModuleShape == QrModuleShape.Square
        && EyeFrameShape == QrEyeShape.Square
        && EyeBallShape == QrEyeShape.Square
        && EyeFrameColor is null
        && EyeBallColor is null
        && Gradient is null
        && Logo is null;

    internal void Validate()
    {
        // An undefined shape would otherwise draw nothing in one writer and a square in the other.
        ThrowIfUndefined(ModuleShape, nameof(ModuleShape));
        ThrowIfUndefined(EyeFrameShape, nameof(EyeFrameShape));
        ThrowIfUndefined(EyeBallShape, nameof(EyeBallShape));

        if (CornerRadius is < 0 or > 0.5 || double.IsNaN(CornerRadius))
            throw new ArgumentOutOfRangeException(nameof(CornerRadius), CornerRadius,
                "Corner radius must be between 0 and 0.5 modules.");

        if (DotScale is < 0.5 or > 1.0 || double.IsNaN(DotScale))
            throw new ArgumentOutOfRangeException(nameof(DotScale), DotScale,
                "Dot scale must be between 0.5 and 1.0 - smaller dots stop scanning reliably.");

        if (EyeFrameColor is not null)
            HexColor.Parse(EyeFrameColor, nameof(EyeFrameColor));

        if (EyeBallColor is not null)
            HexColor.Parse(EyeBallColor, nameof(EyeBallColor));

        Gradient?.Validate();
        Logo?.Validate();
    }

    internal static void ThrowIfUndefined<T>(T value, string paramName) where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
            throw new ArgumentOutOfRangeException(paramName, value, $"{value} is not a {typeof(T).Name}.");
    }
}

/// <summary>A two-stop gradient across the dark modules of a QR symbol.</summary>
public sealed class QrGradient
{
    /// <summary>Hex colour at the start of the gradient.</summary>
    public required string StartColor { get; init; }

    /// <summary>Hex colour at the end of the gradient.</summary>
    public required string EndColor { get; init; }

    /// <summary>Linear sweep or radial burst.</summary>
    public QrGradientKind Kind { get; init; } = QrGradientKind.Linear;

    /// <summary>
    /// Linear only. Degrees clockwise from the positive x axis with y pointing down - 0 runs
    /// left to right, 90 runs top to bottom.
    /// </summary>
    public double AngleDegrees { get; init; }

    internal void Validate()
    {
        HexColor.Parse(StartColor, nameof(StartColor));
        HexColor.Parse(EndColor, nameof(EndColor));
        QrStyleOptions.ThrowIfUndefined(Kind, nameof(Kind));

        if (!double.IsFinite(AngleDegrees))
            throw new ArgumentOutOfRangeException(nameof(AngleDegrees), AngleDegrees,
                "Gradient angle must be a finite number of degrees.");
    }
}

/// <summary>A logo drawn over the centre of a QR symbol.</summary>
/// <remarks>
/// A logo hides modules, and the symbol only survives that through error correction - encode with
/// <see cref="QrErrorCorrection.H"/> when embedding one. PNG is the one image format both writers
/// can carry without a dependency: the SVG writer embeds the bytes as a data URI and the PNG
/// writer decodes and composites them.
/// </remarks>
public sealed class QrLogo
{
    /// <summary>
    /// The logo as PNG bytes: up to 8 bits a sample, not interlaced. The PNG writer also limits it to
    /// 16,777,216 pixels, because it has to decode it.
    /// </summary>
    public required byte[] Png { get; init; }

    /// <summary>
    /// Logo width as a fraction of the symbol width, quiet zone excluded. 0.2 is the safe
    /// ceiling at error correction H; the hard limit is 0.3.
    /// </summary>
    public double SizeFraction { get; init; } = 0.2;

    /// <summary>Clear the modules behind the logo so it sits on clean background.</summary>
    public bool Knockout { get; init; } = true;

    /// <summary>Extra clear space around the logo, in modules, when knockout is on.</summary>
    public double KnockoutPaddingModules { get; init; } = 0.5;

    internal void Validate()
    {
        if (Png is null || !Png.AsSpan().StartsWith(PngPrimitives.Signature))
            throw new ArgumentException("The logo must be a PNG - the bytes do not start with the PNG signature.", nameof(Png));

        if (SizeFraction is <= 0 or > 0.3 || double.IsNaN(SizeFraction))
            throw new ArgumentOutOfRangeException(nameof(SizeFraction), SizeFraction,
                "Logo size must be between 0 and 0.3 of the symbol width - larger logos defeat error correction.");

        if (KnockoutPaddingModules is < 0 or > 2 || double.IsNaN(KnockoutPaddingModules))
            throw new ArgumentOutOfRangeException(nameof(KnockoutPaddingModules), KnockoutPaddingModules,
                "Knockout padding must be between 0 and 2 modules.");
    }
}
