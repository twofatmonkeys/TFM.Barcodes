namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Code 93. Denser than Code 39 - nine modules per character rather than 13 to 16 - and its two
/// check characters are mandatory rather than optional.
/// </summary>
internal static class Code93Encoder
{
    /// <summary>
    /// The 47 encodable characters by symbol value. Values 43-46 are the shift characters used to
    /// reach full ASCII, which this encoder does not emit; they are present so the check-character
    /// arithmetic (which runs over these indices) matches the specification.
    /// </summary>
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%\u0001\u0002\u0003\u0004";

    /// <summary>
    /// Bar/space run lengths per character, three bars and three spaces totalling nine modules,
    /// in the same order as <see cref="Alphabet"/>.
    /// </summary>
    private static readonly ModuleSequence[] Patterns = ModuleSequence.AllFromRuns(
    [
        "131112", "111213", "111312", "111411", "121113", "121212", "121311", "111114",
        "131211", "141111", "211113", "211212", "211311", "221112", "221211", "231111",
        "112113", "112212", "112311", "122112", "132111", "111123", "111222", "111321",
        "121122", "131121", "212112", "212211", "211122", "211221", "221121", "222111",
        "112122", "112221", "122121", "123111", "121131", "311112", "311211", "321111",
        "112131", "113121", "211131", "121221", "312111", "311121", "122211",
    ]);

    /// <summary>Start and stop, '*'. The stop is followed by a one-module termination bar.</summary>
    private static readonly ModuleSequence Guard = ModuleSequence.FromRuns("111141");

    private const int QuietZone = 10;

    public static BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("Code 93 cannot encode an empty value.");

        var upper = value.ToUpperInvariant();
        var values = new List<int>(upper.Length + 2);

        foreach (var c in upper)
        {
            // Only the first 43 are directly encodable; the shift characters are not data.
            var index = Alphabet.IndexOf(c);
            if (index < 0 || index > 42)
                throw new BarcodeException(
                    $"Code 93 cannot encode '{c}': the set is 0-9, A-Z, and the symbols - . $ / + % and space.");
            values.Add(index);
        }

        // Two check characters: C weights the data right-to-left by 1-20, then K does the same over
        // the data plus C, weighted 1-15.
        values.Add(CheckCharacter(values, 20));
        values.Add(CheckCharacter(values, 15));

        var builder = new LinearBuilder(((values.Count + 2) * 9) + 1);
        builder.Add(Guard);
        foreach (var symbol in values)
            builder.Add(Patterns[symbol]);
        builder.Add(Guard);
        builder.Add(new ModuleSequence(1, 1));

        var caption = options.IncludeCaption == true ? upper : null;
        return builder.Build(BarcodeSymbology.Code93, upper, caption,
            options.QuietZoneModules ?? QuietZone);
    }

    private static int CheckCharacter(List<int> values, int maxWeight)
    {
        var sum = 0;
        var weight = 1;
        for (var i = values.Count - 1; i >= 0; i--)
        {
            sum += values[i] * weight;
            weight = weight == maxWeight ? 1 : weight + 1;
        }
        return sum % 47;
    }
}
