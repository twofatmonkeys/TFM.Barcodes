namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Code 128, auto-switching between subsets A, B and C, and the symbol layer beneath GS1-128.
/// </summary>
/// <remarks>
/// Subset C packs two digits into one symbol, so switching into it for a long numeric run roughly
/// halves the width. The switching logic below is the standard greedy rule from the specification's
/// Annex B: use C whenever six or more digits run together (four at the very start or end), and
/// otherwise pick A or B by whether the next non-shared character is a control character.
/// </remarks>
internal static class Code128Encoder
{
    /// <summary>
    /// The Code 128 width table: values 0-106, each six digits of alternating bar/space widths.
    /// The row index IS the symbol value, so the order is load-bearing.
    /// </summary>
    private static readonly ModuleSequence[] Patterns = ModuleSequence.AllFromRuns(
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
    ]);

    private const int CodeC = 99;
    private const int CodeB = 100;
    private const int CodeA = 101;
    private const int StartA = 103;
    private const int StartB = 104;
    private const int StartC = 105;
    private const int Stop = 106;
    private const int Fnc1Value = 102;   // the same in all three subsets

    /// <summary>Stands for Function 1 in data passed to <see cref="Build"/>. Outside ASCII, so no caller can type it.</summary>
    internal const char Fnc1 = '\u0100';

    internal const int QuietZone = 10;   // the specification's minimum

    public static BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("Code 128 cannot encode an empty value.");

        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] > 127)
                throw new BarcodeException(
                    $"Code 128 cannot encode '{value[i]}' at index {i}: only ASCII 0-127 is representable.");
        }

        var caption = options.IncludeCaption == true ? value : null;
        return Build(value, BarcodeSymbology.Code128, value, caption, options.QuietZoneModules ?? QuietZone);
    }

    /// <summary>
    /// Encodes data already known to be ASCII, plus <see cref="Fnc1"/> where Function 1 belongs.
    /// </summary>
    internal static BarcodePattern Build(ReadOnlySpan<char> data, BarcodeSymbology symbology, string value,
        string? caption, int quietZone)
    {
        // Start, checksum and stop on top of the data. Subset switches can need more, and the
        // builder grows if they do.
        var symbols = new SymbolWriter((data.Length + 4) * 11);

        // Pick the starting subset from what the data begins with.
        var leading = data[0] == Fnc1 ? data[1..] : data;
        var subset = ChooseStartSubset(leading);
        symbols.Add(subset switch { 'A' => StartA, 'B' => StartB, _ => StartC });

        var index = 0;
        var digitsEnd = 0;   // end of the digit run last measured, so no run is scanned twice

        while (index < data.Length)
        {
            var c = data[index];
            if (c == Fnc1)
            {
                symbols.Add(Fnc1Value);
                index++;
                continue;
            }

            if (index >= digitsEnd)
                digitsEnd = index + DigitsAt(data[index..]);
            var digits = digitsEnd - index;

            if (subset == 'C')
            {
                if (digits >= 2)
                {
                    symbols.Add(((c - '0') * 10) + (data[index + 1] - '0'));
                    index += 2;
                    continue;
                }

                // Out of digit pairs: fall back to whichever of A or B suits what follows.
                subset = SubsetFor(c);
                symbols.Add(subset == 'A' ? CodeA : CodeB);
                continue;
            }

            if (WorthSwitchingToC(digits, reachesEnd: digitsEnd == data.Length))
            {
                subset = 'C';
                symbols.Add(CodeC);
                continue;
            }

            if (!FitsSubset(c, subset))
            {
                subset = subset == 'A' ? 'B' : 'A';
                symbols.Add(subset == 'A' ? CodeA : CodeB);
                continue;
            }

            symbols.Add(SymbolValue(c, subset));
            index++;
        }

        return symbols.Finish().Build(symbology, value, caption, quietZone);
    }

    /// <summary>Draws symbols while keeping the modulo-103 checksum over them.</summary>
    private ref struct SymbolWriter(int expectedModules)
    {
        private LinearBuilder _builder = new(expectedModules);
        private int _checksum;
        private int _count;

        public void Add(int symbol)
        {
            _builder.Add(Patterns[symbol]);

            // The start symbol and the one after it both weigh 1. Reducing as it goes keeps the sum
            // small however long the value is.
            var weight = _count == 0 ? 1 : _count % 103;
            _checksum = (_checksum + (symbol * weight)) % 103;
            _count++;
        }

        public LinearBuilder Finish()
        {
            _builder.Add(Patterns[_checksum]);
            _builder.Add(Patterns[Stop]);

            // The stop pattern carries a final two-module bar beyond its six runs.
            _builder.Add(new ModuleSequence(0b11, 2));
            return _builder;
        }
    }

    private static char ChooseStartSubset(ReadOnlySpan<char> data)
    {
        // Four or more leading digits (or an all-digit value) is worth starting in C.
        var digits = DigitsAt(data);
        if (digits >= 4 || (digits == data.Length && digits == 2))
            return 'C';

        return SubsetFor(data[0]);
    }

    /// <summary>
    /// The Annex B rule: six digits mid-value, or four when the run reaches the end of it. An odd
    /// run waits one character, since C consumes digits in pairs and would leave one stray.
    /// </summary>
    private static bool WorthSwitchingToC(int digits, bool reachesEnd) =>
        digits % 2 == 0 && digits >= (reachesEnd ? 4 : 6);

    private static int DigitsAt(ReadOnlySpan<char> data)
    {
        var count = data.IndexOfAnyExceptInRange('0', '9');
        return count < 0 ? data.Length : count;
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
