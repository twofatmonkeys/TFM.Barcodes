namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Code 128, auto-switching between subsets A, B and C.
/// </summary>
/// <remarks>
/// Subset C packs two digits into one symbol, so switching into it for a long numeric run roughly
/// halves the width. The switching logic below is the standard greedy rule from the specification's
/// Annex B: use C whenever six or more digits run together (four at the very start or end), and
/// otherwise pick A or B by whether the next non-shared character is a control character.
/// </remarks>
internal sealed class Code128Encoder : ISymbologyEncoder
{
    /// <summary>
    /// The Code 128 width table: values 0-106, each six digits of alternating bar/space widths.
    /// The row index IS the symbol value, so the order is load-bearing.
    /// </summary>
    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312",
        "132212", "221213", "221312", "231212", "112232", "122132", "122231", "113222",
        "123122", "123221", "223211", "221132", "221231", "213212", "223112", "312131",
        "311222", "321122", "321221", "312212", "322112", "322211", "212123", "212321",
        "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121",
        "313121", "211331", "231131", "213113", "213311", "213131", "311123", "311321",
        "331121", "312113", "312311", "332111", "314111", "221411", "431111", "111224",
        "111422", "121124", "121421", "141122", "141221", "112214", "112412", "122114",
        "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112",
        "421211", "212141", "214121", "412121", "111143", "111341", "131141", "114113",
        "114311", "411113", "411311", "113141", "114131", "311141", "411131", "211412",
        "211214", "211232", "233111",
    ];

    private const int CodeC = 99;
    private const int CodeB = 100;
    private const int CodeA = 101;
    private const int StartA = 103;
    private const int StartB = 104;
    private const int StartC = 105;
    private const int Stop = 106;

    private const int QuietZone = 10;   // the specification's minimum

    public BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("Code 128 cannot encode an empty value.");

        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] > 127)
                throw new BarcodeException(
                    $"Code 128 cannot encode '{value[i]}' at index {i}: only ASCII 0-127 is representable.");
        }

        var values = BuildSymbolValues(value);

        // Modulo-103 checksum: the start value plus each subsequent value weighted by its position.
        var checksum = values[0];
        for (var i = 1; i < values.Count; i++)
            checksum += values[i] * i;
        values.Add(checksum % 103);
        values.Add(Stop);

        var builder = new LinearBuilder();
        foreach (var symbol in values)
            builder.AddRuns(Patterns[symbol]);

        // The stop pattern carries a final two-module bar beyond its six runs.
        builder.AddRun(dark: true, length: 2);

        var caption = options.IncludeCaption == true ? value : null;
        return builder.Build(BarcodeSymbology.Code128, value, caption,
            options.QuietZoneModules ?? QuietZone);
    }

    /// <summary>Chooses subsets and emits the symbol values for the data, without checksum or stop.</summary>
    private static List<int> BuildSymbolValues(string value)
    {
        var values = new List<int>(value.Length + 4);

        // Pick the starting subset from what the data begins with.
        var subset = ChooseStartSubset(value);
        values.Add(subset switch { 'A' => StartA, 'B' => StartB, _ => StartC });

        var index = 0;
        while (index < value.Length)
        {
            if (subset == 'C')
            {
                if (DigitsAt(value, index) >= 2)
                {
                    values.Add(((value[index] - '0') * 10) + (value[index + 1] - '0'));
                    index += 2;
                    continue;
                }

                // Out of digit pairs: fall back to whichever of A or B suits what follows.
                subset = SubsetFor(value[index]);
                values.Add(subset == 'A' ? CodeA : CodeB);
                continue;
            }

            if (ShouldSwitchToC(value, index))
            {
                subset = 'C';
                values.Add(CodeC);
                continue;
            }

            var c = value[index];
            if (!FitsSubset(c, subset))
            {
                subset = subset == 'A' ? 'B' : 'A';
                values.Add(subset == 'A' ? CodeA : CodeB);
                continue;
            }

            values.Add(SymbolValue(c, subset));
            index++;
        }

        return values;
    }

    private static char ChooseStartSubset(string value)
    {
        // Four or more leading digits (or an all-digit value) is worth starting in C.
        var digits = DigitsAt(value, 0);
        if (digits >= 4 || (digits == value.Length && digits >= 2 && digits % 2 == 0))
            return 'C';

        return SubsetFor(value[0]);
    }

    /// <summary>
    /// The Annex B rule: six digits mid-string, or four when the run reaches the end of the value.
    /// A run has to be even to be worth entering C, since C consumes digits in pairs.
    /// </summary>
    private static bool ShouldSwitchToC(string value, int index)
    {
        var digits = DigitsAt(value, index);
        if (digits < 4)
            return false;

        var reachesEnd = index + digits == value.Length;
        var threshold = reachesEnd ? 4 : 6;

        if (digits < threshold)
            return false;

        // An odd run entered at this position would leave a stray digit; start one later instead,
        // which the next iteration will find as an even run.
        return digits % 2 == 0;
    }

    private static int DigitsAt(string value, int index)
    {
        var count = 0;
        while (index + count < value.Length && char.IsAsciiDigit(value[index + count]))
            count++;
        return count;
    }

    /// <summary>Which of A or B a character needs, when it is not in the shared range.</summary>
    private static char SubsetFor(char c) => c < 32 ? 'A' : 'B';

    private static bool FitsSubset(char c, char subset) =>
        subset == 'A' ? c < 96 : c >= 32;

    private static int SymbolValue(char c, char subset)
    {
        if (subset == 'B')
            return c - 32;                    // subset B is ASCII 32-127 at value 0-95

        return c >= 32 ? c - 32 : c + 64;     // subset A is ASCII 32-95 then the controls 0-31
    }
}
