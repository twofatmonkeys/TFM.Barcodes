namespace TFM.Barcodes.Tests;

/// <summary>
/// Checks the structural rules each specification states about its own symbols.
/// </summary>
/// <remarks>
/// This is the half of the verification that <see cref="RoundTripTests"/> cannot do. A round-trip
/// reads the modules back through the same width tables that produced them, so a mistyped table
/// entry would cancel out and pass. These rules come from the specifications instead - "Code 39
/// has exactly three wide elements in nine", "every Code 128 symbol is eleven modules" - so a
/// wrong entry breaks them. Between the two, a table typo has nowhere to hide.
/// </remarks>
public class SymbologyStructureTests
{
    [Fact]
    public void Every_Code128_symbol_is_eleven_modules_of_three_bars_and_three_spaces()
    {
        // Cover a wide spread of symbol values: printable ASCII exercises subsets A and B, and the
        // digit run pulls in subset C.
        var value = string.Concat(Enumerable.Range(32, 95).Select(c => (char)c)) + "0123456789";
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code128);

        var runs = LinearDecoder.Runs(pattern.ToModuleString());

        // The final two-module bar terminates the stop symbol and is not part of a six-run group.
        Assert.Equal(1, runs.Count % 6);
        Assert.Equal(2, runs[^1]);
        runs.RemoveAt(runs.Count - 1);

        for (var i = 0; i < runs.Count; i += 6)
        {
            var symbol = runs.GetRange(i, 6);
            Assert.Equal(11, symbol.Sum());

            // Every element is 1 to 4 modules wide - nothing in the table exceeds 4.
            Assert.All(symbol, run => Assert.InRange(run, 1, 4));
        }
    }

    [Fact]
    public void Every_Code39_character_has_exactly_three_wide_elements_in_nine()
    {
        // The full encodable alphabet, so every table row is exercised.
        var value = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code39);

        var runs = LinearDecoder.Runs(pattern.ToModuleString());

        // Nine elements per character with a one-module gap between characters.
        Assert.Equal(0, (runs.Count + 1) % 10);

        for (var i = 0; i < runs.Count; i += 10)
        {
            var character = runs.GetRange(i, 9);

            Assert.All(character, run => Assert.InRange(run, 1, 2));
            Assert.Equal(3, character.Count(run => run == 2));

            if (i + 9 < runs.Count)
                Assert.Equal(1, runs[i + 9]);   // the inter-character gap
        }
    }

    [Fact]
    public void Every_Code93_character_is_nine_modules_of_three_bars_and_three_spaces()
    {
        var value = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code93);

        var runs = LinearDecoder.Runs(pattern.ToModuleString());

        Assert.Equal(1, runs.Count % 6);
        Assert.Equal(1, runs[^1]);              // the termination bar
        runs.RemoveAt(runs.Count - 1);

        for (var i = 0; i < runs.Count; i += 6)
        {
            var character = runs.GetRange(i, 6);
            Assert.Equal(9, character.Sum());
            Assert.All(character, run => Assert.InRange(run, 1, 4));
        }
    }

    [Fact]
    public void Every_Itf_digit_has_exactly_two_wide_elements_in_five()
    {
        var pattern = Barcode.Encode("0123456789", BarcodeSymbology.Itf);
        var runs = LinearDecoder.Runs(pattern.ToModuleString());

        // Strip the four start elements and the three stop elements.
        var body = runs.GetRange(4, runs.Count - 7);
        Assert.Equal(0, body.Count % 10);

        for (var pair = 0; pair < body.Count / 10; pair++)
        {
            var bars = new List<int>();
            var spaces = new List<int>();

            for (var element = 0; element < 5; element++)
            {
                bars.Add(body[(pair * 10) + (element * 2)]);
                spaces.Add(body[(pair * 10) + (element * 2) + 1]);
            }

            Assert.Equal(2, bars.Count(run => run == 2));
            Assert.Equal(2, spaces.Count(run => run == 2));
            Assert.All(bars, run => Assert.InRange(run, 1, 2));
            Assert.All(spaces, run => Assert.InRange(run, 1, 2));
        }
    }

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "5901234123457", 95)]
    [InlineData(BarcodeSymbology.UpcA, "036000291452", 95)]
    [InlineData(BarcodeSymbology.Ean8, "96385074", 67)]
    [InlineData(BarcodeSymbology.UpcE, "01278907", 51)]
    public void Ean_and_Upc_symbols_are_their_specified_width(
        BarcodeSymbology symbology, string value, int expectedModules)
    {
        var pattern = Barcode.Encode(value, symbology);
        Assert.Equal(expectedModules, pattern.ModuleCount);
    }

    [Fact]
    public void Ean_left_hand_digits_carry_the_parity_their_position_requires()
    {
        // Odd-parity patterns have an odd number of dark modules and even-parity ones an even
        // number - that is what "parity" names, and it is what carries the thirteenth digit.
        var pattern = Barcode.Encode("5901234123457", BarcodeSymbology.Ean13);
        var modules = pattern.ToModuleString();

        // First digit 5 selects the parity pattern OEEOOE.
        const string expectedParity = "OEEOOE";

        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(3 + (i * 7), 7);
            var dark = chunk.Count(m => m == '1');
            var isOdd = dark % 2 == 1;

            Assert.True(isOdd == (expectedParity[i] == 'O'),
                $"Left digit {i} should be {expectedParity[i]}-parity but had {dark} dark modules.");
        }

        // Right-hand digits are always the complement of the odd-parity left pattern, so they carry
        // an even number of dark modules and always start with a bar.
        for (var i = 0; i < 6; i++)
        {
            var chunk = modules.Substring(50 + (i * 7), 7);
            Assert.Equal(0, chunk.Count(m => m == '1') % 2);
            Assert.Equal('1', chunk[0]);
        }
    }

    [Fact]
    public void Every_Codabar_character_has_seven_elements()
    {
        var pattern = Barcode.Encode("A0123456789-$:/.+B", BarcodeSymbology.Codabar);
        var runs = LinearDecoder.Runs(pattern.ToModuleString());

        Assert.Equal(0, (runs.Count + 1) % 8);

        for (var i = 0; i < runs.Count; i += 8)
        {
            var character = runs.GetRange(i, 7);
            Assert.All(character, run => Assert.InRange(run, 1, 2));

            if (i + 7 < runs.Count)
                Assert.Equal(1, runs[i + 7]);   // the inter-character gap
        }
    }

    [Fact]
    public void A_linear_symbol_starts_and_ends_with_a_bar()
    {
        // A symbol ending in a space would let the quiet zone swallow the last element, which is a
        // classic way to produce a barcode that scans intermittently.
        BarcodeSymbology[] linear =
        [
            BarcodeSymbology.Code128, BarcodeSymbology.Code39, BarcodeSymbology.Code93,
            BarcodeSymbology.Ean13, BarcodeSymbology.Ean8, BarcodeSymbology.UpcA,
            BarcodeSymbology.Itf, BarcodeSymbology.Codabar,
        ];

        foreach (var symbology in linear)
        {
            var value = symbology switch
            {
                BarcodeSymbology.Ean13 => "5901234123457",
                BarcodeSymbology.Ean8 => "96385074",
                BarcodeSymbology.UpcA => "036000291452",
                BarcodeSymbology.Itf => "1234",
                BarcodeSymbology.Codabar => "A123B",
                _ => "TEST123",
            };

            var modules = Barcode.Encode(value, symbology).ToModuleString();

            Assert.Equal('1', modules[0]);
            Assert.Equal('1', modules[^1]);
        }
    }
}
