namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Code 39. Each character is nine elements - five bars and four spaces - of which exactly three
/// are wide, which is where the name comes from. Wide elements are drawn at 2:1 here (the
/// specification allows 2:1 to 3:1; 2:1 is the narrowest and so the most compact).
/// </summary>
internal sealed class Code39Encoder : ISymbologyEncoder
{
    /// <summary>
    /// The character set, indexed by symbol value. The modulo-43 check character uses these same
    /// indices, so the order is load-bearing.
    /// </summary>
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    /// <summary>
    /// Element widths per character, narrow (n) or wide (w), alternating bar/space starting with a
    /// bar. Nine elements each, in the same order as <see cref="Alphabet"/>.
    /// </summary>
    private static readonly string[] Patterns =
    [
        "nnnwwnwnn", "wnnwnnnnw", "nnwwnnnnw", "wnwwnnnnn", "nnnwwnnnw",
        "wnnwwnnnn", "nnwwwnnnn", "nnnwnnwnw", "wnnwnnwnn", "nnwwnnwnn",
        "wnnnnwnnw", "nnwnnwnnw", "wnwnnwnnn", "nnnnwwnnw", "wnnnwwnnn",
        "nnwnwwnnn", "nnnnnwwnw", "wnnnnwwnn", "nnwnnwwnn", "nnnnwwwnn",
        "wnnnnnnww", "nnwnnnnww", "wnwnnnnwn", "nnnnwnnww", "wnnnwnnwn",
        "nnwnwnnwn", "nnnnnnwww", "wnnnnnwwn", "nnwnnnwwn", "nnnnwnwwn",
        "wwnnnnnnw", "nwwnnnnnw", "wwwnnnnnn", "nwnnwnnnw", "wwnnwnnnn",
        "nwwnwnnnn", "nwnnnnwnw", "wwnnnnwnn", "nwwnnnwnn", "nwnwnwnnn",
        "nwnwnnnwn", "nwnnnwnwn", "nnnwnwnwn",
    ];

    /// <summary>The start and stop character, '*'. Not part of the encodable alphabet.</summary>
    private const string Guard = "nwnnwnwnn";

    private const int QuietZone = 10;

    public BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("Code 39 cannot encode an empty value.");

        var upper = value.ToUpperInvariant();

        foreach (var c in upper)
        {
            if (Alphabet.IndexOf(c) < 0)
                throw new BarcodeException(
                    $"Code 39 cannot encode '{c}': the set is 0-9, A-Z, and the symbols - . $ / + % and space.");
        }

        var payload = upper;
        if (options.AppendChecksum)
        {
            var sum = 0;
            foreach (var c in upper)
                sum += Alphabet.IndexOf(c);
            payload += Alphabet[sum % 43];
        }

        var builder = new LinearBuilder();
        AppendCharacter(builder, Guard);

        foreach (var c in payload)
        {
            builder.AddRun(dark: false, length: 1);            // the inter-character gap
            AppendCharacter(builder, Patterns[Alphabet.IndexOf(c)]);
        }

        builder.AddRun(dark: false, length: 1);
        AppendCharacter(builder, Guard);

        // Code 39 is conventionally captioned with the asterisks that delimit it.
        var caption = options.IncludeCaption == true ? $"*{payload}*" : null;
        return builder.Build(BarcodeSymbology.Code39, payload, caption,
            options.QuietZoneModules ?? QuietZone);
    }

    private static void AppendCharacter(LinearBuilder builder, string pattern)
    {
        var dark = true;
        foreach (var element in pattern)
        {
            builder.AddRun(dark, element == 'w' ? 2 : 1);
            dark = !dark;
        }
    }
}
