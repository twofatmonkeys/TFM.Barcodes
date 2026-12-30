namespace TFM.Barcodes;

/// <summary>
/// Per-encode overrides. Every member defaults to "whatever this symbology's own convention is",
/// so the common case is to pass nothing at all.
/// </summary>
public sealed class BarcodeOptions
{
    /// <summary>
    /// Whether the encoded symbol carries a human-readable caption. Null - the default - follows
    /// the symbology: EAN, UPC, ITF-14 and GS1-128 print theirs, everything else does not.
    /// </summary>
    public bool? IncludeCaption { get; init; }

    /// <summary>
    /// Quiet-zone modules to reserve on each side. Null - the default - uses the symbology's
    /// specified minimum. Setting this below that minimum is allowed but will hurt scanning;
    /// a negative value is rejected.
    /// </summary>
    public int? QuietZoneModules { get; init; }

    /// <summary>
    /// Appends the optional modulo-43 check character for Code 39, or the modulo-10 check digit for
    /// plain Interleaved 2 of 5. Off by default because both are optional in their specifications
    /// and a reader that is not expecting one will report it as data.
    /// </summary>
    public bool AppendChecksum { get; init; }

    /// <summary>
    /// Width of a wide bar or space, in modules, for the symbologies built from narrow and wide
    /// elements: Interleaved 2 of 5, ITF-14, Code 39 and Codabar. 2 is the most compact and 3 the
    /// most tolerant of poor printing; nothing else is accepted. Null - the default - follows the
    /// symbology: 3 for ITF-14, because GS1 requires at least 2.25, and 2 for the rest. Ignored by
    /// every other symbology.
    /// </summary>
    public int? WideRatio { get; init; }

    /// <summary>QR error-correction level. Ignored by every other symbology.</summary>
    public QrErrorCorrection QrErrorCorrection { get; init; } = QrErrorCorrection.M;

    /// <summary>
    /// Forces a QR version (1-40, giving a 21x21 to 177x177 grid). Null - the default - picks the
    /// smallest version the data fits. A version too small for the data is an error, not a nudge.
    /// </summary>
    public int? QrVersion { get; init; }

    internal static readonly BarcodeOptions Default = new();

    /// <summary>Rejects settings that are wrong whatever the symbology.</summary>
    internal void Validate()
    {
        if (QuietZoneModules < 0)
            throw new BarcodeException($"Quiet zone must be zero or more modules, but got {QuietZoneModules}.");

        if (WideRatio is not (null or 2 or 3))
            throw new BarcodeException($"Wide ratio must be 2 or 3, but got {WideRatio}.");
    }
}
