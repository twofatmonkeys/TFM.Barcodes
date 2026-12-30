namespace TFM.Barcodes.Tests;

/// <summary>
/// Whole symbols pinned against module strings assembled by hand from the published symbology
/// tables - never captured from this library's output.
/// </summary>
/// <remarks>
/// <para>
/// That authorship rule is the entire value of this file. <see cref="RoundTripTests"/> and
/// <see cref="ZxingCrossCheckTests"/> prove the machinery; these strings prove the tables against
/// the specifications themselves. Each expected value is built one character per line with the
/// table row it came from alongside, so a failure is adjudicated against the cited specification,
/// not against the encoder. If a vector ever fails, the derivation wins until the specification
/// says otherwise - never "fix" one by pasting encoder output.
/// </para>
/// </remarks>
public class GoldenVectorTests
{
    [Fact]
    public void Ean13_matches_a_hand_assembled_symbol()
    {
        // 5901234123457 - the worked example used across the EAN-13 literature (ISO/IEC 15420,
        // GS1 General Specifications 5.2). The first digit 5 is not encoded directly; it selects
        // parity OEEOOE for the six left-hand digits (GS1 encodation table). O = set A (odd
        // parity), E = set B (even parity); the right half always uses set C.
        const string expected =
            "101" +      // normal guard
            "0001011" +  // 9, set A
            "0100111" +  // 0, set B
            "0110011" +  // 1, set B
            "0010011" +  // 2, set A
            "0111101" +  // 3, set A
            "0011101" +  // 4, set B
            "01010" +    // centre guard
            "1100110" +  // 1, set C
            "1101100" +  // 2, set C
            "1000010" +  // 3, set C
            "1011100" +  // 4, set C
            "1001110" +  // 5, set C
            "1000100" +  // 7 (check digit), set C
            "101";       // normal guard

        var pattern = Barcode.Encode("5901234123457", BarcodeSymbology.Ean13);

        Assert.Equal(95, expected.Length);
        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Ean8_matches_a_hand_assembled_symbol()
    {
        // 96385074 - the classic published EAN-8 example. Four set-A digits, centre guard, four
        // set-C digits; EAN-8 uses no parity selection.
        const string expected =
            "101" +      // normal guard
            "0001011" +  // 9, set A
            "0101111" +  // 6, set A
            "0111101" +  // 3, set A
            "0110111" +  // 8, set A
            "01010" +    // centre guard
            "1001110" +  // 5, set C
            "1110010" +  // 0, set C
            "1000100" +  // 7, set C
            "1011100" +  // 4 (check digit), set C
            "101";       // normal guard

        var pattern = Barcode.Encode("96385074", BarcodeSymbology.Ean8);

        Assert.Equal(67, expected.Length);
        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void UpcA_matches_a_hand_assembled_symbol()
    {
        // 036000291452 - the published UPC-A worked example. All six left digits use set A, all
        // six right digits use set C; there is no parity selection in UPC-A.
        const string expected =
            "101" +      // normal guard
            "0001101" +  // 0, set A
            "0111101" +  // 3, set A
            "0101111" +  // 6, set A
            "0001101" +  // 0, set A
            "0001101" +  // 0, set A
            "0001101" +  // 0, set A
            "01010" +    // centre guard
            "1101100" +  // 2, set C
            "1110100" +  // 9, set C
            "1100110" +  // 1, set C
            "1011100" +  // 4, set C
            "1001110" +  // 5, set C
            "1101100" +  // 2 (check digit), set C
            "101";       // normal guard

        var pattern = Barcode.Encode("036000291452", BarcodeSymbology.UpcA);

        Assert.Equal(95, expected.Length);
        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void UpcE_matches_a_hand_assembled_symbol()
    {
        // 01234565: number system 0, digits 123456, check digit 5. Neither the number system nor
        // the check digit is encoded as a character; together they select the parity pattern
        // EOOEEO from the GS1 UPC-E encodation table (number system 0, check digit 5 row). The
        // check digit 5 is verifiable by expanding to UPC-A 01234500006 (last digit 6 means
        // "digits 1-5, four zeros, 6") and running the mod-10 calculation: odd positions
        // (0+2+4+0+0+6) * 3 + even positions (1+3+5+0+0) = 45, check = 5.
        const string expected =
            "101" +      // start guard
            "0110011" +  // 1, set B (even)
            "0010011" +  // 2, set A (odd)
            "0111101" +  // 3, set A (odd)
            "0011101" +  // 4, set B (even)
            "0111001" +  // 5, set B (even)
            "0101111" +  // 6, set A (odd)
            "010101";    // terminator

        var pattern = Barcode.Encode("01234565", BarcodeSymbology.UpcE);

        Assert.Equal(51, expected.Length);
        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Code39_matches_a_hand_assembled_symbol()
    {
        // "A" between the mandatory start/stop asterisks, one narrow-space gap between characters.
        // Widths from the ISO/IEC 16388 table (narrow = 1 module, wide = 2), each character being
        // nine elements bar-space-bar-space-bar-space-bar-space-bar:
        //   * = N W N N W N W N N  ->  1 00 1 0 11 0 11 0 1
        //   A = W N N N N W N N W  ->  11 0 1 0 1 00 1 0 11
        const string expected =
            "100101101101" +  // *
            "0" +             // inter-character gap
            "110101001011" +  // A
            "0" +             // inter-character gap
            "100101101101";   // *

        var pattern = Barcode.Encode("A", BarcodeSymbology.Code39);

        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Code128_subset_C_matches_a_hand_assembled_symbol()
    {
        // "1234" is four digits, so the optimiser starts in subset C and packs digit pairs.
        // Codewords: Start C = 105, "12" = 12, "34" = 34,
        // check = (105 + 1*12 + 2*34) mod 103 = 185 mod 103 = 82, then stop.
        // Element widths from the ISO/IEC 15417 symbol character table, six elements
        // bar-space-bar-space-bar-space (the stop has a seventh element):
        //   105 = 2 1 1 2 3 2,  12 = 1 1 2 2 3 2,  34 = 1 3 1 1 2 3,  82 = 1 2 1 2 4 1,
        //   stop = 2 3 3 1 1 1 2.
        const string expected =
            "11010011100" +   // Start C (105)
            "10110011100" +   // 12
            "10001011000" +   // 34
            "10010011110" +   // check character (82)
            "1100011101011";  // stop

        var pattern = Barcode.Encode("1234", BarcodeSymbology.Code128);

        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Code128_subset_B_matches_a_hand_assembled_symbol()
    {
        // "HI" exercises the letter rows of the same table, which the subset C vector never
        // touches. Codewords: Start B = 104, H = 40, I = 41,
        // check = (104 + 1*40 + 2*41) mod 103 = 226 mod 103 = 20.
        // Widths: 104 = 2 1 1 2 1 4,  40 = 2 3 1 1 1 3,  41 = 2 3 1 3 1 1,  20 = 2 2 1 2 3 1.
        const string expected =
            "11010010000" +   // Start B (104)
            "11000101000" +   // H (40)
            "11000100010" +   // I (41)
            "11001001110" +   // check character (20)
            "1100011101011";  // stop

        var pattern = Barcode.Encode("HI", BarcodeSymbology.Code128);

        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Code93_matches_a_hand_assembled_symbol()
    {
        // "93" plus the two mandatory check characters. Check C weights data from the right
        // starting at 1: (3*1 + 9*2) mod 47 = 21 = L. Check K then weights data plus C the same
        // way: (21*1 + 3*2 + 9*3) mod 47 = 54 mod 47 = 7. Element widths from the AIM USS Code 93
        // table, six elements bar-space-bar-space-bar-space totalling nine modules:
        //   start/stop = 1 1 1 1 4 1,  9 = 1 4 1 1 1 1,  3 = 1 1 1 4 1 1,
        //   L = 1 1 1 1 2 3,  7 = 1 1 1 1 1 4, and the symbol ends with a termination bar.
        const string expected =
            "101011110" +  // start
            "100001010" +  // 9
            "101000010" +  // 3
            "101011000" +  // check C (L)
            "101010000" +  // check K (7)
            "101011110" +  // stop
            "1";           // termination bar

        var pattern = Barcode.Encode("93", BarcodeSymbology.Code93);

        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Itf_matches_a_hand_assembled_symbol()
    {
        // "1234" interleaved per ISO/IEC 16390: each digit is five elements, two of them wide
        // (narrow = 1 module, wide = 2). In each pair the first digit supplies the bars and the
        // second the spaces, interleaved bar-space-bar-space...
        //   1 = W N N N W,  2 = N W N N W,  3 = W W N N N,  4 = N N W N W.
        // Pair (1,2): bars W N N N W over spaces N W N N W -> 11 0 1 00 1 0 1 0 11 00.
        // Pair (3,4): bars W W N N N over spaces N N W N W -> 11 0 11 0 1 00 1 0 1 00.
        const string expected =
            "1010" +            // start: narrow bar, space, bar, space
            "11010010101100" +  // pair (1,2)
            "11011010010100" +  // pair (3,4)
            "1101";             // stop: wide bar, narrow space, narrow bar

        var pattern = Barcode.Encode("1234", BarcodeSymbology.Itf);

        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Itf14_matches_a_hand_assembled_symbol()
    {
        // 15400141288718 - a GTIN-14 whose check digit verifies by the GS1 mod-10 rule:
        // (1*3 + 5 + 4*3 + 0 + 0*3 + 1 + 4*3 + 1 + 2*3 + 8 + 8*3 + 7 + 1*3) = 82, check = 8.
        // Same five-element table as plain ITF, seven interleaved pairs:
        //   0 = N N W W N,  1 = W N N N W,  2 = N W N N W,  4 = N N W N W,
        //   5 = W N W N N,  7 = N N N W W,  8 = W N N W N.
        const string expected =
            "1010" +            // start
            "11001010010110" +  // pair (1,5): bars W N N N W over spaces W N W N N
            "10101100100110" +  // pair (4,0): bars N N W N W over spaces N N W W N
            "10010110110100" +  // pair (0,1): bars N N W W N over spaces W N N N W
            "10010110101100" +  // pair (4,1): bars N N W N W over spaces W N N N W
            "10011010100110" +  // pair (2,8): bars N W N N W over spaces W N N W N
            "11010101100100" +  // pair (8,7): bars W N N W N over spaces N N N W W
            "11001010100110" +  // pair (1,8): bars W N N N W over spaces W N N W N
            "1101";             // stop

        var pattern = Barcode.Encode("15400141288718", BarcodeSymbology.Itf14, new BarcodeOptions { WideRatio = 2 });

        Assert.Equal(expected, pattern.ToModuleString());
    }

    [Fact]
    public void Codabar_matches_a_hand_assembled_symbol()
    {
        // "A1B" with one narrow-space gap between characters. Widths from the AIM USS Codabar
        // (ANSI/AIM BC3) table, seven elements bar-space-bar-space-bar-space-bar:
        //   A = N N W W N W N  ->  1 0 11 00 1 00 1
        //   1 = N N N N W W N  ->  1 0 1 0 11 00 1
        //   B = N W N W N N W  ->  1 00 1 00 1 0 11
        const string expected =
            "1011001001" +  // A
            "0" +           // inter-character gap
            "101011001" +   // 1
            "0" +           // inter-character gap
            "1001001011";   // B

        var pattern = Barcode.Encode("A1B", BarcodeSymbology.Codabar);

        Assert.Equal(expected, pattern.ToModuleString());
    }

    // ---- wide elements at 3:1 ------------------------------------------------------------------
    // The same element sequences as the symbols above, with each wide element three modules.

    [Fact]
    public void Itf14_defaults_to_three_to_one()
    {
        const string expected =
            "1010" +                // start
            "111000101000101110" +  // pair (1,5)
            "101011100010001110" +  // pair (4,0)
            "100010111011101000" +  // pair (0,1)
            "100010111010111000" +  // pair (4,1)
            "100011101010001110" +  // pair (2,8)
            "111010101110001000" +  // pair (8,7)
            "111000101010001110" +  // pair (1,8)
            "11101";                // stop

        var pattern = Barcode.Encode("15400141288718", BarcodeSymbology.Itf14);

        Assert.Equal(expected, pattern.ToModuleString());

        // GS1 General Specifications 5.3.2.3 gives the width as P(4N + 6) + N + 6 modules for P pairs
        // at a ratio of N, plus the two ten-module quiet zones.
        Assert.Equal((7 * ((4 * 3) + 6)) + 3 + 6 + 20, pattern.ModuleCount + (2 * pattern.QuietZoneModules));
    }

    [Fact]
    public void Itf_at_three_to_one_matches_a_hand_assembled_symbol()
    {
        const string expected =
            "1010" +                // start
            "111010001010111000" +  // pair (1,2)
            "111011101000101000" +  // pair (3,4)
            "11101";                // stop

        Assert.Equal(expected, Barcode.Encode("1234", BarcodeSymbology.Itf,
            new BarcodeOptions { WideRatio = 3 }).ToModuleString());
    }

    [Fact]
    public void Code39_at_three_to_one_matches_a_hand_assembled_symbol()
    {
        const string expected =
            "100010111011101" + "0" +   // *
            "111010100010111" + "0" +   // A
            "100010111011101";          // *

        Assert.Equal(expected, Barcode.Encode("A", BarcodeSymbology.Code39,
            new BarcodeOptions { WideRatio = 3 }).ToModuleString());
    }

    [Fact]
    public void Codabar_at_three_to_one_matches_a_hand_assembled_symbol()
    {
        const string expected =
            "1011100010001" + "0" +   // A
            "10101110001" + "0" +     // 1
            "1000100010111";          // B

        Assert.Equal(expected, Barcode.Encode("A1B", BarcodeSymbology.Codabar,
            new BarcodeOptions { WideRatio = 3 }).ToModuleString());
    }

    // ---- GS1-128 -------------------------------------------------------------------------------

    [Fact]
    public void Gs1128_symbol_values_match_a_hand_assembled_sequence()
    {
        // Start C 105 and FNC1 102, then the digits in pairs. The checksum by hand:
        // 105 + 102*1 + 1*2 + 9*3 + 31*4 + 23*5 + 45*6 + 67*7 + 89*8 + 7*9 = 1989, mod 103 = 32.
        var pattern = Barcode.Encode("(01)09312345678907", BarcodeSymbology.Gs1128);

        Assert.Equal([105, 102, 1, 9, 31, 23, 45, 67, 89, 7, 32, 106], LinearDecoder.Code128SymbolValues(pattern));
    }

    [Fact]
    public void Qr_data_codewords_match_a_hand_assembled_stream()
    {
        // "HELLO WORLD" at version 1, level Q - the canonical worked example (Thonky's QR code
        // tutorial walks this exact input; the bytes below were re-derived by hand from
        // ISO/IEC 18004 alphanumeric mode rather than copied):
        //   mode 0010, count 000001011 (11 chars),
        //   pairs HE = 17*45+14 = 779, LL = 966, "O " = 1116, WO = 1464, RL = 1236 (11 bits each),
        //   final D = 13 (6 bits), terminator 0000, pad to a byte boundary,
        //   then alternating pad bytes 11101100 and 00010001 to fill the 13-codeword capacity.
        // The matrix itself is deliberately not pinned: mask choice depends on penalty scoring,
        // and placement, masking and format info are proven end-to-end by the ZXing decode. The
        // 13 error-correction codewords are likewise not pinned here - given these data bytes
        // they are fully determined, and QrTests verifies them by Reed-Solomon syndromes.
        byte[] expectedData = [32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236];

        var pattern = Barcode.Encode("HELLO WORLD", BarcodeSymbology.Qr,
            new BarcodeOptions { QrVersion = 1, QrErrorCorrection = QrErrorCorrection.Q });

        var symbol = QrDecoder.Decode(pattern);

        Assert.Equal(1, symbol.Version);
        Assert.Equal((int)QrErrorCorrection.Q, symbol.Ecc);

        var block = Assert.Single(symbol.Blocks);
        Assert.Equal(26, block.Length);
        Assert.Equal(expectedData, block[..expectedData.Length]);
    }
}
