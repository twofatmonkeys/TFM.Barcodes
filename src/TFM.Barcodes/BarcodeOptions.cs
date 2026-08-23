namespace TFM.Barcodes;

/// <summary>
/// Per-encode overrides. Every member defaults to "whatever this symbology's own convention is",
/// so the common case is to pass nothing at all.
/// </summary>
public sealed class BarcodeOptions
{
    /// <summary>
    /// Whether the encoded symbol carries a human-readable caption. Null - the default - follows
    /// the symbology: EAN, UPC and ITF-14 print their digits, everything else does not.
    /// </summary>
    public bool? IncludeCaption { get; init; }

    /// <summary>
    /// Quiet-zone modules to reserve on each side. Null - the default - uses the symbology's
    /// specified minimum. Setting this below that minimum is allowed but will hurt scanning.
    /// </summary>
    public int? QuietZoneModules { get; init; }

    /// <summary>
    /// Appends the optional modulo-43 check character for Code 39, or the modulo-10 check digit for
    /// plain Interleaved 2 of 5. Off by default because both are optional in their specifications
    /// and a reader that is not expecting one will report it as data.
    /// </summary>
    public bool AppendChecksum { get; init; }

    /// <summary>QR error-correction level. Ignored by every other symbology.</summary>
    public QrErrorCorrection QrErrorCorrection { get; init; } = QrErrorCorrection.M;

    /// <summary>
    /// Forces a QR version (1-40, giving a 21x21 to 177x177 grid). Null - the default - picks the
    /// smallest version the data fits. A version too small for the data is an error, not a nudge.
    /// </summary>
    public int? QrVersion { get; init; }

    internal static readonly BarcodeOptions Default = new();
}
