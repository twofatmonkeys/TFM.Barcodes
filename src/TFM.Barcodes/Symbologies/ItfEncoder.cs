namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Interleaved 2 of 5, and its fixed-length logistics form ITF-14.
/// </summary>
/// <remarks>
/// "Interleaved" is literal: digits are encoded in pairs, the first digit as the five bars and the
/// second as the five spaces between them. That is why the digit count must be even, and why a
/// value with an odd count is left-padded with a zero rather than rejected.
/// </remarks>
internal sealed class ItfEncoder : ISymbologyEncoder
{
    private readonly BarcodeSymbology _symbology;

    public ItfEncoder(BarcodeSymbology symbology) => _symbology = symbology;

    /// <summary>
    /// Five elements per digit, of which exactly two are wide. Indexed by digit; 'w' is drawn at
    /// twice the width of 'n'.
    /// </summary>
    private static readonly string[] Patterns =
    [
        "nnwwn", "wnnnw", "nwnnw", "wwnnn", "nnwnw",
        "wnwnn", "nwwnn", "nnnww", "wnnwn", "nwnwn",
    ];

    private const int QuietZone = 10;

    public BarcodePattern Encode(string value, BarcodeOptions options)
    {
        var digits = Normalise(value, options);

        var builder = new LinearBuilder();

        // Start: narrow bar, narrow space, narrow bar, narrow space.
        builder.AddRuns("1111");

        for (var i = 0; i < digits.Length; i += 2)
        {
            var bars = Patterns[digits[i] - '0'];
            var spaces = Patterns[digits[i + 1] - '0'];

            for (var element = 0; element < 5; element++)
            {
                builder.AddRun(dark: true, length: bars[element] == 'w' ? 2 : 1);
                builder.AddRun(dark: false, length: spaces[element] == 'w' ? 2 : 1);
            }
        }

        // Stop: wide bar, narrow space, narrow bar.
        builder.AddRun(dark: true, length: 2);
        builder.AddRun(dark: false, length: 1);
        builder.AddRun(dark: true, length: 1);

        // ITF-14 is a shipping-carton symbology and is always captioned; plain ITF is not.
        var captionByDefault = _symbology == BarcodeSymbology.Itf14;
        var caption = (options.IncludeCaption ?? captionByDefault) ? Caption(digits) : null;

        return builder.Build(_symbology, digits, caption, options.QuietZoneModules ?? QuietZone);
    }

    private string Normalise(string value, BarcodeOptions options)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BarcodeException($"{_symbology} cannot encode an empty value.");

        var digits = value.Replace(" ", string.Empty).Replace("-", string.Empty);

        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
                throw new BarcodeException($"{_symbology} cannot encode '{c}': digits only.");
        }

        if (_symbology == BarcodeSymbology.Itf14)
        {
            if (digits.Length == 13)
                return digits + EanUpcEncoder.CheckDigit(digits);

            if (digits.Length != 14)
                throw new BarcodeException(
                    $"ITF-14 needs 14 digits, or 13 for the check digit to be calculated, but got {digits.Length}.");

            var expected = EanUpcEncoder.CheckDigit(digits[..13]);
            if (digits[13] != expected)
                throw new BarcodeException(
                    $"ITF-14 check digit is wrong for '{digits}': expected {expected}, got {digits[13]}.");

            return digits;
        }

        if (options.AppendChecksum)
            digits += EanUpcEncoder.CheckDigit(digits);

        // Digits are consumed in pairs, so an odd count gets a leading zero rather than a rejection.
        // Padding on the left is the convention, since it never changes the numeric value.
        if (digits.Length % 2 == 1)
            digits = "0" + digits;

        return digits;
    }

    /// <summary>ITF-14 conventionally prints grouped; plain ITF prints as-is.</summary>
    private string Caption(string digits)
    {
        if (_symbology != BarcodeSymbology.Itf14 || digits.Length != 14)
            return digits;

        return $"{digits[0]} {digits[1..8]} {digits[8..13]} {digits[13]}";
    }
}
