namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Codabar. Still the standard in blood banking and library circulation, which is why it is here
/// despite its age.
/// </summary>
/// <remarks>
/// The value is wrapped in start and stop characters drawn from A, B, C and D. Callers may supply
/// their own (the first and last character of the value) or let this default to A and B.
/// </remarks>
internal static class CodabarEncoder
{
    /// <summary>Encodable characters by symbol value, followed by the four start/stop characters.</summary>
    private const string Alphabet = "0123456789-$:/.+ABCD";

    /// <summary>
    /// Seven elements per character, narrow or wide, alternating bar/space starting with a bar.
    /// In the same order as <see cref="Alphabet"/>.
    /// </summary>
    private static readonly ModuleSequence[][] Patterns = ModuleSequence.AllFromElements(
    [
        "nnnnnww", "nnnnwwn", "nnnwnnw", "wwnnnnn", "nnwnnwn",
        "wnnnnwn", "nwnnnnw", "nwnnwnn", "nwwnnnn", "wnnwnnn",
        "nnnwwnn", "nnwwnnn", "wnnnwnw", "wnwnnnw", "wnwnwnn",
        "nnwnwnw", "nnwwnwn", "nwnwnnw", "nnnwnww", "nnnwwwn",
    ]);

    private const int QuietZone = 10;

    public static BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("Codabar cannot encode an empty value.");

        var upper = value.ToUpperInvariant();

        // Accept a value that already carries its own start and stop characters; otherwise wrap it.
        var hasGuards = upper.Length >= 2
            && IsGuard(upper[0])
            && IsGuard(upper[^1]);

        var payload = hasGuards ? upper : $"A{upper}B";
        if (payload.Length == 2)
            throw new BarcodeException("Codabar cannot encode an empty value: there is nothing between the start and stop characters.");

        foreach (var c in payload.AsSpan(1..^1))
        {
            var index = Alphabet.IndexOf(c);
            if (index < 0 || index > 15)
                throw new BarcodeException(
                    $"Codabar cannot encode '{c}': the set is 0-9 and the symbols - $ : / . + , with A-D reserved for start and stop.");
        }

        var patterns = Patterns[options.WideRatio ?? 2];
        var builder = new LinearBuilder(payload.Length * 14);

        for (var i = 0; i < payload.Length; i++)
        {
            if (i > 0)
                builder.AddGap();

            builder.Add(patterns[Alphabet.IndexOf(payload[i])]);
        }

        var caption = options.IncludeCaption == true ? payload : null;
        return builder.Build(BarcodeSymbology.Codabar, payload, caption,
            options.QuietZoneModules ?? QuietZone);
    }

    private static bool IsGuard(char c) => c is 'A' or 'B' or 'C' or 'D';
}
