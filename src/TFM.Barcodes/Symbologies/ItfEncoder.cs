namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Interleaved 2 of 5, and its fixed-length logistics form ITF-14.
/// </summary>
/// <remarks>
/// "Interleaved" is literal: digits are encoded in pairs, the first digit as the five bars and the
/// second as the five spaces between them. That is why the digit count must be even, and why a
/// value with an odd count is left-padded with a zero rather than rejected.
/// </remarks>
internal static class ItfEncoder
{
    /// <summary>
    /// Five elements per digit, of which exactly two are wide. Indexed by digit.
    /// </summary>
    private static readonly string[] Digits =
    [
        "nnwwn", "wnnnw", "nwnnw", "wwnnn", "nnwnw",
        "wnwnn", "nwwnn", "nnnww", "wnnwn", "nwnwn",
    ];

    /// <summary>Every pair of digits already interleaved, indexed by wide ratio and then 0 to 99.</summary>
    private static readonly ModuleSequence[][] Pairs = ModuleSequence.AllFromElements(
        [.. Enumerable.Range(0, 100).Select(pair => Interleave(Digits[pair / 10], Digits[pair % 10]))]);

    private static string Interleave(string bars, string spaces) =>
        string.Concat(bars.Zip(spaces, (bar, space) => $"{bar}{space}"));

    private const int QuietZone = 10;

    public static BarcodePattern Encode(string value, BarcodeSymbology symbology, BarcodeOptions options)
    {
        var digits = Normalise(value, symbology, options);

        // GS1 General Specifications 5.3.2.2 puts ITF-14 between 2.25:1 and 3:1.
        var isItf14 = symbology == BarcodeSymbology.Itf14;
        var ratio = options.WideRatio ?? (isItf14 ? 3 : 2);
        var pairs = Pairs[ratio];

        // Each pair has four wide elements and six narrow; start is 4 modules and stop is ratio + 2.
        var builder = new LinearBuilder((digits.Length / 2 * ((4 * ratio) + 6)) + ratio + 6);

        // Start: narrow bar, narrow space, narrow bar, narrow space.
        builder.Add(ModuleSequence.FromRuns("1111"));

        for (var i = 0; i < digits.Length; i += 2)
            builder.Add(pairs[((digits[i] - '0') * 10) + digits[i + 1] - '0']);

        // Stop: wide bar, narrow space, narrow bar.
        builder.Add(ModuleSequence.FromElements("wnn", ratio));

        // ITF-14 is a shipping-carton symbology and is always captioned; plain ITF is not.
        var caption = (options.IncludeCaption ?? isItf14) ? Caption(digits, symbology) : null;

        return builder.Build(symbology, digits, caption, options.QuietZoneModules ?? QuietZone);
    }

    private static string Normalise(string value, BarcodeSymbology symbology, BarcodeOptions options)
    {
        var digits = value.Replace(" ", string.Empty).Replace("-", string.Empty);
        if (string.IsNullOrWhiteSpace(digits))
            throw new BarcodeException($"{symbology} cannot encode an empty value.");

        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
                throw new BarcodeException($"{symbology} cannot encode '{c}': digits only.");
        }

        if (symbology == BarcodeSymbology.Itf14)
        {
            if (digits.Length == 13)
                return digits + EanUpcEncoder.CheckDigit(digits);

            if (digits.Length != 14)
                throw new BarcodeException(
                    $"ITF-14 needs 14 digits, or 13 for the check digit to be calculated, but got {digits.Length}.");

            var expected = EanUpcEncoder.CheckDigit(digits.AsSpan()[..13]);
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
    private static string Caption(string digits, BarcodeSymbology symbology)
    {
        if (symbology != BarcodeSymbology.Itf14 || digits.Length != 14)
            return digits;

        return $"{digits[0]} {digits[1..8]} {digits[8..13]} {digits[13]}";
    }
}
