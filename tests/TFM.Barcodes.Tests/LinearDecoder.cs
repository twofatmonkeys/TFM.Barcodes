using System.Text;

namespace TFM.Barcodes.Tests;

/// <summary>
/// A reference decoder for the linear symbologies, used to prove the encoders by round-trip.
/// </summary>
/// <remarks>
/// <para>
/// This works the way a scanner does and the encoders do not: it takes the finished module string,
/// measures the bar and space runs, and reads the symbol back out of them. So it independently
/// exercises symbol assembly, guard patterns, checksums, parity selection, interleaving and
/// character ordering - a mistake in any of those shows up as a failed round-trip.
/// </para>
/// <para>
/// What it deliberately does not prove is the width tables themselves. Decoding necessarily uses
/// the same published tables the encoder does, so a wrong entry would cancel out. That gap is
/// covered separately: <see cref="GoldenVectorTests"/> pins whole symbols against module strings
/// hand-assembled from the published tables, <see cref="ZxingCrossCheckTests"/> reads the rendered
/// PNGs back with a third-party decoder, and <see cref="SymbologyStructureTests"/> asserts the
/// structural rules each specification states. Together they close what a round-trip alone cannot.
/// </para>
/// </remarks>
internal static class LinearDecoder
{
    /// <summary>Collapses a module string into alternating run lengths, starting with a bar.</summary>
    internal static List<int> Runs(string modules)
    {
        var runs = new List<int>();
        if (modules.Length == 0)
            return runs;

        // Every linear symbology in this library starts with a bar, so a leading space would mean
        // the symbol was assembled wrongly - surface it rather than silently tolerating it.
        if (modules[0] != '1')
            throw new FormatException("A linear symbol must start with a bar.");

        var current = modules[0];
        var length = 0;

        foreach (var m in modules)
        {
            if (m == current)
            {
                length++;
                continue;
            }

            runs.Add(length);
            current = m;
            length = 1;
        }

        runs.Add(length);
        return runs;
    }

    // ---- Code 128 ------------------------------------------------------------------------------

    private static readonly string[] Code128Patterns =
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

    /// <summary>The symbol values from start character to stop, the checksum proven right.</summary>
    internal static List<int> Code128SymbolValues(BarcodePattern pattern)
    {
        var runs = Runs(pattern.ToModuleString());

        // The trailing two-module bar belongs to the stop symbol; drop it so the rest divides by 6.
        if (runs.Count % 6 != 1)
            throw new FormatException($"Code 128 run count {runs.Count} is not a whole number of symbols plus the termination bar.");
        runs.RemoveAt(runs.Count - 1);

        var values = new List<int>();
        for (var i = 0; i < runs.Count; i += 6)
        {
            var key = string.Concat(runs.GetRange(i, 6));
            var value = Array.IndexOf(Code128Patterns, key);
            if (value < 0)
                throw new FormatException($"Code 128 symbol '{key}' at run {i} is not in the width table.");
            values.Add(value);
        }

        if (values[^1] != 106)
            throw new FormatException("Code 128 does not end with the stop symbol.");

        // Verify the modulo-103 checksum from the decoded values rather than trusting it.
        var checksum = (long)values[0];
        for (var i = 1; i < values.Count - 2; i++)
            checksum += (long)values[i] * i;

        if (checksum % 103 != values[^2])
            throw new FormatException(
                $"Code 128 checksum is wrong: computed {checksum % 103}, symbol carries {values[^2]}.");

        return values;
    }

    /// <summary>
    /// Decodes Code 128 or GS1-128. The Function 1 that makes a symbol GS1-128 is required or refused
    /// to match the symbology, and any later one comes back as the group separator a scanner sends.
    /// </summary>
    public static string DecodeCode128(BarcodePattern pattern)
    {
        const int Fnc1 = 102;

        var values = Code128SymbolValues(pattern);
        var isGs1 = pattern.Symbology == BarcodeSymbology.Gs1128;
        if (isGs1 != (values[1] == Fnc1))
            throw new FormatException("Only GS1-128 has Function 1 straight after its start character.");

        var subset = values[0] switch
        {
            103 => 'A',
            104 => 'B',
            105 => 'C',
            _ => throw new FormatException($"Code 128 does not start with a start symbol (got {values[0]})."),
        };

        var text = new StringBuilder();
        for (var i = isGs1 ? 2 : 1; i < values.Count - 2; i++)
        {
            var value = values[i];

            if (value == Fnc1)
            {
                text.Append(isGs1 ? '\u001D' : throw new FormatException("Function 1 in plain Code 128."));
                continue;
            }

            if (value is 99 or 100 or 101 && !(subset == 'C' && value == 99))
            {
                // A code-set switch, not data. In subset C, 99 would be the data pair "99", so the
                // check above keeps that case as data.
                subset = value switch { 99 => 'C', 100 => 'B', _ => 'A' };
                continue;
            }

            if (subset == 'C')
            {
                text.Append(value.ToString("D2", System.Globalization.CultureInfo.InvariantCulture));
                continue;
            }

            if (subset == 'B')
                text.Append((char)(value + 32));
            else
                text.Append(value < 64 ? (char)(value + 32) : (char)(value - 64));
        }

        return text.ToString();
    }

    // ---- Code 39 -------------------------------------------------------------------------------

    private const string Code39Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    private static readonly string[] Code39Patterns =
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

    private const string Code39Guard = "nwnnwnwnn";

    public static string DecodeCode39(BarcodePattern pattern)
    {
        var runs = Runs(pattern.ToModuleString());

        // Nine elements per character, one separator space between characters.
        if ((runs.Count + 1) % 10 != 0)
            throw new FormatException($"Code 39 run count {runs.Count} is not a whole number of characters.");

        var characters = (runs.Count + 1) / 10;
        var text = new StringBuilder();

        for (var i = 0; i < characters; i++)
        {
            var key = Widths(runs, i * 10, 9);

            if (i == 0 || i == characters - 1)
            {
                if (key != Code39Guard)
                    throw new FormatException($"Code 39 {(i == 0 ? "start" : "stop")} character is wrong.");
                continue;
            }

            var value = Array.IndexOf(Code39Patterns, key);
            if (value < 0)
                throw new FormatException($"Code 39 character '{key}' at index {i} is not in the width table.");

            text.Append(Code39Alphabet[value]);
        }

        return text.ToString();
    }

    /// <summary>
    /// Reads a run of elements back as narrow/wide: 1 module for narrow, and 2 or 3 for wide. The
    /// whole symbol must use the same width for every wide element.
    /// </summary>
    private static string Widths(List<int> runs, int start, int count)
    {
        var wide = runs.Max();
        var key = new StringBuilder(count);
        for (var i = 0; i < count; i++)
        {
            var run = runs[start + i];
            key.Append(run == 1 ? 'n' : run == wide && wide <= 3 ? 'w' : throw new FormatException(
                $"Element at run {start + i} is {run} modules, in a symbol whose wide elements are {wide}."));
        }
        return key.ToString();
    }

    // ---- Code 93 -------------------------------------------------------------------------------

    private const string Code93Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    private static readonly string[] Code93Patterns =
    [
        "131112", "111213", "111312", "111411", "121113", "121212", "121311", "111114",
        "131211", "141111", "211113", "211212", "211311", "221112", "221211", "231111",
        "112113", "112212", "112311", "122112", "132111", "111123", "111222", "111321",
        "121122", "131121", "212112", "212211", "211122", "211221", "221121", "222111",
        "112122", "112221", "122121", "123111", "121131", "311112", "311211", "321111",
        "112131", "113121", "211131", "121221", "312111", "311121", "122211",
    ];

    private const string Code93Guard = "111141";

    public static string DecodeCode93(BarcodePattern pattern)
    {
        var runs = Runs(pattern.ToModuleString());

        // Six runs per character, plus the single termination bar at the end.
        if (runs.Count % 6 != 1)
            throw new FormatException($"Code 93 run count {runs.Count} is not a whole number of characters plus the termination bar.");
        runs.RemoveAt(runs.Count - 1);

        var values = new List<int>();
        var characters = runs.Count / 6;

        for (var i = 0; i < characters; i++)
        {
            var key = string.Concat(runs.GetRange(i * 6, 6));

            if (i == 0 || i == characters - 1)
            {
                if (key != Code93Guard)
                    throw new FormatException($"Code 93 {(i == 0 ? "start" : "stop")} character is wrong.");
                continue;
            }

            var value = Array.IndexOf(Code93Patterns, key);
            if (value < 0)
                throw new FormatException($"Code 93 character '{key}' at index {i} is not in the width table.");

            values.Add(value);
        }

        // Recompute both check characters over the decoded data.
        var data = values.GetRange(0, values.Count - 2);
        var c = Code93Check(data, 20);
        var k = Code93Check([.. data, c], 15);

        if (values[^2] != c || values[^1] != k)
            throw new FormatException(
                $"Code 93 check characters are wrong: computed ({c},{k}), symbol carries ({values[^2]},{values[^1]}).");

        return string.Concat(data.Select(v => Code93Alphabet[v]));
    }

    private static int Code93Check(List<int> values, int maxWeight)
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

    // ---- EAN and UPC ---------------------------------------------------------------------------

    private static readonly string[] LeftOdd =
    [
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011",
    ];

    private static readonly string[] LeftEven =
    [
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111",
    ];

    private static readonly string[] Right =
    [
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100",
    ];

    private static readonly string[] Ean13Parity =
    [
        "OOOOOO", "OOEOEE", "OOEEOE", "OOEEEO", "OEOOEE",
        "OEEOOE", "OEEEOO", "OEOEOE", "OEOEEO", "OEEOEO",
    ];

    public static string DecodeEanUpc(BarcodePattern pattern)
    {
        var modules = pattern.ToModuleString();

        return pattern.Symbology switch
        {
            BarcodeSymbology.Ean13 => DecodeEan13(modules),
            BarcodeSymbology.UpcA => DecodeUpcA(modules),
            BarcodeSymbology.Ean8 => DecodeEan8(modules),
            BarcodeSymbology.UpcE => DecodeUpcE(modules),
            _ => throw new FormatException($"{pattern.Symbology} is not an EAN or UPC symbology."),
        };
    }

    private static string DecodeEan13(string modules)
    {
        Expect(modules, 0, "101", "EAN-13 start guard");
        Expect(modules, 45, "01010", "EAN-13 centre guard");
        Expect(modules, 92, "101", "EAN-13 end guard");

        if (modules.Length != 95)
            throw new FormatException($"EAN-13 must be 95 modules, but was {modules.Length}.");

        // The parity of the six left-hand digits encodes the first digit, so read parity as we go.
        var parity = new StringBuilder(6);
        var digits = new StringBuilder(13);

        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(3 + (i * 7), 7);
            var odd = Array.IndexOf(LeftOdd, chunk);

            if (odd >= 0)
            {
                parity.Append('O');
                digits.Append((char)('0' + odd));
                continue;
            }

            var even = Array.IndexOf(LeftEven, chunk);
            if (even < 0)
                throw new FormatException($"EAN-13 left digit {i} pattern '{chunk}' is not in either table.");

            parity.Append('E');
            digits.Append((char)('0' + even));
        }

        var first = Array.IndexOf(Ean13Parity, parity.ToString());
        if (first < 0)
            throw new FormatException($"EAN-13 parity pattern '{parity}' does not encode a leading digit.");

        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(50 + (i * 7), 7);
            var value = Array.IndexOf(Right, chunk);
            if (value < 0)
                throw new FormatException($"EAN-13 right digit {i} pattern '{chunk}' is not in the table.");
            digits.Append((char)('0' + value));
        }

        var result = (char)('0' + first) + digits.ToString();
        VerifyCheckDigit(result, "EAN-13");
        return result;
    }

    private static string DecodeUpcA(string modules)
    {
        Expect(modules, 0, "101", "UPC-A start guard");
        Expect(modules, 45, "01010", "UPC-A centre guard");
        Expect(modules, 92, "101", "UPC-A end guard");

        var digits = new StringBuilder(12);

        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(3 + (i * 7), 7);
            var value = Array.IndexOf(LeftOdd, chunk);
            if (value < 0)
                throw new FormatException($"UPC-A left digit {i} pattern '{chunk}' is not odd-parity.");
            digits.Append((char)('0' + value));
        }

        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(50 + (i * 7), 7);
            var value = Array.IndexOf(Right, chunk);
            if (value < 0)
                throw new FormatException($"UPC-A right digit {i} pattern '{chunk}' is not in the table.");
            digits.Append((char)('0' + value));
        }

        var result = digits.ToString();
        VerifyCheckDigit(result, "UPC-A");
        return result;
    }

    private static string DecodeEan8(string modules)
    {
        Expect(modules, 0, "101", "EAN-8 start guard");
        Expect(modules, 31, "01010", "EAN-8 centre guard");
        Expect(modules, 64, "101", "EAN-8 end guard");

        var digits = new StringBuilder(8);

        for (var i = 0; i < 4; i++)
        {
            var chunk = modules.Substring(3 + (i * 7), 7);
            var value = Array.IndexOf(LeftOdd, chunk);
            if (value < 0)
                throw new FormatException($"EAN-8 left digit {i} pattern '{chunk}' is not odd-parity.");
            digits.Append((char)('0' + value));
        }

        for (var i = 0; i < 4; i++)
        {
            var chunk = modules.Substring(36 + (i * 7), 7);
            var value = Array.IndexOf(Right, chunk);
            if (value < 0)
                throw new FormatException($"EAN-8 right digit {i} pattern '{chunk}' is not in the table.");
            digits.Append((char)('0' + value));
        }

        var result = digits.ToString();
        VerifyCheckDigit(result, "EAN-8");
        return result;
    }

    private static readonly string[] UpcEParity =
    [
        "EEEOOO", "EEOEOO", "EEOOEO", "EEOOOE", "EOEEOO",
        "EOOEEO", "EOOOEE", "EOEOEO", "EOEOOE", "EOOEOE",
    ];

    private static string DecodeUpcE(string modules)
    {
        Expect(modules, 0, "101", "UPC-E start guard");
        Expect(modules, 45, "010101", "UPC-E stop guard");

        var parity = new StringBuilder(6);
        var digits = new StringBuilder(6);

        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(3 + (i * 7), 7);
            var odd = Array.IndexOf(LeftOdd, chunk);

            if (odd >= 0)
            {
                parity.Append('O');
                digits.Append((char)('0' + odd));
                continue;
            }

            var even = Array.IndexOf(LeftEven, chunk);
            if (even < 0)
                throw new FormatException($"UPC-E digit {i} pattern '{chunk}' is not in either table.");

            parity.Append('E');
            digits.Append((char)('0' + even));
        }

        // Number system 1 uses the complement of the number system 0 parity table.
        var read = parity.ToString();
        var check = Array.IndexOf(UpcEParity, read);
        var system = '0';

        if (check < 0)
        {
            var flipped = string.Concat(read.Select(p => p == 'E' ? 'O' : 'E'));
            check = Array.IndexOf(UpcEParity, flipped);
            system = '1';
        }

        if (check < 0)
            throw new FormatException($"UPC-E parity pattern '{read}' does not encode a check digit.");

        return $"{system}{digits}{(char)('0' + check)}";
    }

    private static void Expect(string modules, int offset, string expected, string what)
    {
        if (offset + expected.Length > modules.Length
            || modules.Substring(offset, expected.Length) != expected)
        {
            throw new FormatException($"{what} is missing at module {offset}.");
        }
    }

    private static void VerifyCheckDigit(string digits, string what)
    {
        var sum = 0;
        var weight = 3;
        for (var i = digits.Length - 2; i >= 0; i--)
        {
            sum += (digits[i] - '0') * weight;
            weight = weight == 3 ? 1 : 3;
        }

        var expected = (char)('0' + ((10 - (sum % 10)) % 10));
        if (digits[^1] != expected)
            throw new FormatException($"{what} check digit is wrong: expected {expected}, read {digits[^1]}.");
    }

    // ---- Interleaved 2 of 5 --------------------------------------------------------------------

    private static readonly string[] ItfPatterns =
    [
        "nnwwn", "wnnnw", "nwnnw", "wwnnn", "nnwnw",
        "wnwnn", "nwwnn", "nnnww", "wnnwn", "nwnwn",
    ];

    public static string DecodeItf(BarcodePattern pattern)
    {
        var runs = Runs(pattern.ToModuleString());

        // Start is four narrow elements, stop is wide-narrow-narrow; ten elements per digit pair.
        if (runs.Count < 7 || (runs.Count - 7) % 10 != 0)
            throw new FormatException($"ITF run count {runs.Count} is not a start, whole digit pairs and a stop.");

        for (var i = 0; i < 4; i++)
        {
            if (runs[i] != 1)
                throw new FormatException("ITF start pattern is not four narrow elements.");
        }

        if (Widths(runs, runs.Count - 3, 3) != "wnn")
            throw new FormatException("ITF stop pattern is not wide-narrow-narrow.");

        var pairs = (runs.Count - 7) / 10;
        var digits = new StringBuilder(pairs * 2);

        for (var p = 0; p < pairs; p++)
        {
            var elements = Widths(runs, 4 + (p * 10), 10);
            digits.Append(LookupItf(string.Concat(elements.Where((_, i) => i % 2 == 0))));
            digits.Append(LookupItf(string.Concat(elements.Where((_, i) => i % 2 == 1))));
        }

        return digits.ToString();
    }

    private static char LookupItf(string key)
    {
        var value = Array.IndexOf(ItfPatterns, key);
        if (value < 0)
            throw new FormatException($"ITF pattern '{key}' is not in the width table.");
        return (char)('0' + value);
    }

    // ---- Codabar -------------------------------------------------------------------------------

    private const string CodabarAlphabet = "0123456789-$:/.+ABCD";

    private static readonly string[] CodabarPatterns =
    [
        "nnnnnww", "nnnnwwn", "nnnwnnw", "wwnnnnn", "nnwnnwn",
        "wnnnnwn", "nwnnnnw", "nwnnwnn", "nwwnnnn", "wnnwnnn",
        "nnnwwnn", "nnwwnnn", "wnnnwnw", "wnwnnnw", "wnwnwnn",
        "nnwnwnw", "nnwwnwn", "nwnwnnw", "nnnwnww", "nnnwwwn",
    ];

    public static string DecodeCodabar(BarcodePattern pattern)
    {
        var runs = Runs(pattern.ToModuleString());

        // Seven elements per character, one separator space between characters.
        if ((runs.Count + 1) % 8 != 0)
            throw new FormatException($"Codabar run count {runs.Count} is not a whole number of characters.");

        var characters = (runs.Count + 1) / 8;
        var text = new StringBuilder();

        for (var i = 0; i < characters; i++)
        {
            var key = Widths(runs, i * 8, 7);
            var value = Array.IndexOf(CodabarPatterns, key);
            if (value < 0)
                throw new FormatException($"Codabar character '{key}' at index {i} is not in the width table.");

            text.Append(CodabarAlphabet[value]);
        }

        return text.ToString();
    }

    /// <summary>Decodes whichever linear symbology the pattern carries.</summary>
    public static string Decode(BarcodePattern pattern) => pattern.Symbology switch
    {
        BarcodeSymbology.Code128 or BarcodeSymbology.Gs1128 => DecodeCode128(pattern),
        BarcodeSymbology.Code39 => DecodeCode39(pattern),
        BarcodeSymbology.Code93 => DecodeCode93(pattern),
        BarcodeSymbology.Ean13 or BarcodeSymbology.Ean8
            or BarcodeSymbology.UpcA or BarcodeSymbology.UpcE => DecodeEanUpc(pattern),
        BarcodeSymbology.Itf or BarcodeSymbology.Itf14 => DecodeItf(pattern),
        BarcodeSymbology.Codabar => DecodeCodabar(pattern),
        _ => throw new FormatException($"{pattern.Symbology} is not a linear symbology."),
    };
}
