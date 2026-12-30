namespace TFM.Barcodes.Tests;

public class QrTests
{
    public static TheoryData<string> Values() =>
    [
        "HELLO WORLD",
        "https://github.com/twofatmonkeys/TFM.Barcodes",
        "1234567890",
        "A",
        "0",
        "GC-ABCDEF",
        "The quick brown fox jumps over the lazy dog.",
        "Two Fat Monkeys - Paperwork 2026",
        "$1,234.56 AUD",
        "12345678901234567890123456789012345678901234567890",
        "Ready to scan? +61 2 5555 0100",
    ];

    [Theory]
    [MemberData(nameof(Values))]
    public void A_symbol_reads_back_as_the_value_that_went_in(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr);
        var symbol = QrDecoder.Decode(pattern);

        Assert.Equal(value, symbol.Text);
    }

    [Theory]
    [InlineData(QrErrorCorrection.L)]
    [InlineData(QrErrorCorrection.M)]
    [InlineData(QrErrorCorrection.Q)]
    [InlineData(QrErrorCorrection.H)]
    public void Every_error_correction_level_round_trips_and_reports_itself(QrErrorCorrection level)
    {
        var pattern = Barcode.Encode("TFM PAPERWORK", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = level });

        var symbol = QrDecoder.Decode(pattern);

        Assert.Equal("TFM PAPERWORK", symbol.Text);
        Assert.Equal((int)level, symbol.Ecc);
    }

    [Theory]
    [MemberData(nameof(Values))]
    public void Every_error_correction_block_is_a_valid_Reed_Solomon_codeword(string value)
    {
        // The defining property of a Reed-Solomon codeword is that it evaluates to zero at each of
        // the generator polynomial's roots. Checking those syndromes verifies the parity bytes
        // against the mathematics of the code rather than against the routine that produced them,
        // so an error in the field arithmetic or the generator cannot pass unnoticed.
        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr);
        var symbol = QrDecoder.Decode(pattern);

        Assert.NotEmpty(symbol.Blocks);

        foreach (var block in symbol.Blocks)
        {
            for (var i = 0; i < symbol.EccLength; i++)
            {
                // Horner's rule over GF(256), evaluating the block as a polynomial at a^i.
                var root = Power(0x02, i);
                var syndrome = 0;

                foreach (var codeword in block)
                    syndrome = Multiply((byte)syndrome, root) ^ codeword;

                Assert.Equal(0, syndrome);
            }
        }
    }

    private static byte Multiply(byte x, byte y)
    {
        var result = 0;
        for (var i = 7; i >= 0; i--)
        {
            result = (result << 1) ^ ((result >> 7) * 0x11D);
            result ^= ((y >> i) & 1) * x;
        }
        return (byte)result;
    }

    private static byte Power(byte value, int exponent)
    {
        byte result = 1;
        for (var i = 0; i < exponent; i++)
            result = Multiply(result, value);
        return result;
    }

    [Fact]
    public void A_version_1_symbol_is_21_modules_square()
    {
        var pattern = Barcode.Encode("HELLO", BarcodeSymbology.Qr);

        Assert.True(pattern.IsMatrix);
        Assert.Equal(21, pattern.ModuleCount);
        Assert.Equal(21, pattern.RowCount);
        Assert.Equal(4, pattern.QuietZoneModules);
    }

    [Fact]
    public void The_three_finder_patterns_are_where_the_specification_puts_them()
    {
        var pattern = Barcode.Encode("FINDER", BarcodeSymbology.Qr);
        var size = pattern.ModuleCount;

        foreach (var (ox, oy) in new[] { (0, 0), (size - 7, 0), (0, size - 7) })
        {
            for (var dy = 0; dy < 7; dy++)
            {
                for (var dx = 0; dx < 7; dx++)
                {
                    // Concentric rings: dark border, light ring, dark 3x3 core.
                    var ring = Math.Max(Math.Abs(dx - 3), Math.Abs(dy - 3));
                    var expected = ring != 2;

                    Assert.Equal(expected, pattern[ox + dx, oy + dy]);
                }
            }
        }
    }

    [Fact]
    public void The_timing_patterns_alternate_along_row_and_column_six()
    {
        var pattern = Barcode.Encode("TIMING", BarcodeSymbology.Qr);
        var size = pattern.ModuleCount;

        for (var i = 8; i < size - 8; i++)
        {
            Assert.Equal(i % 2 == 0, pattern[i, 6]);
            Assert.Equal(i % 2 == 0, pattern[6, i]);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(20)]
    [InlineData(40)]
    public void A_forced_version_produces_that_version(int version)
    {
        // Version 7 and above carry the extra version-information blocks, so crossing that boundary
        // is worth covering explicitly.
        var pattern = Barcode.Encode("TFM", BarcodeSymbology.Qr,
            new BarcodeOptions { QrVersion = version });

        Assert.Equal((version * 4) + 17, pattern.ModuleCount);

        var symbol = QrDecoder.Decode(pattern);
        Assert.Equal(version, symbol.Version);
        Assert.Equal("TFM", symbol.Text);
    }

    [Fact]
    public void The_smallest_version_that_fits_is_chosen()
    {
        // The published capacity table says a version 1 symbol at level M holds exactly 20
        // alphanumeric characters. Sitting the test right on that boundary checks the capacity
        // arithmetic against the specification, not just that some version was picked.
        var exactlyFull = Barcode.Encode(new string('A', 20), BarcodeSymbology.Qr);
        var oneTooMany = Barcode.Encode(new string('A', 21), BarcodeSymbology.Qr);

        Assert.Equal(21, exactlyFull.ModuleCount);   // version 1
        Assert.Equal(25, oneTooMany.ModuleCount);    // version 2

        // Version 2 at level M holds 38, so the same boundary applies one version up.
        Assert.Equal(25, Barcode.Encode(new string('A', 38), BarcodeSymbology.Qr).ModuleCount);
        Assert.Equal(29, Barcode.Encode(new string('A', 39), BarcodeSymbology.Qr).ModuleCount);
    }

    [Fact]
    public void A_numeric_value_packs_denser_than_the_same_length_of_letters()
    {
        // Numeric mode is 10 bits per 3 characters against 8 per character for bytes, so a long
        // digit string must fit a smaller symbol. If mode selection ever silently fell back to
        // byte mode, this is what would catch it.
        var digits = Barcode.Encode(new string('1', 40), BarcodeSymbology.Qr);
        var letters = Barcode.Encode(new string('a', 40), BarcodeSymbology.Qr);

        Assert.True(digits.ModuleCount < letters.ModuleCount,
            $"Expected numeric to be smaller, but got {digits.ModuleCount} against {letters.ModuleCount}.");
    }

    [Fact]
    public void Encoding_from_many_threads_at_once_gives_the_same_symbols()
    {
        // Every version shares cached tables and pooled buffers, which hold whatever was there before.
        var versions = Enumerable.Range(1, 40).ToArray();
        string Encode(int version)
        {
            var pattern = Barcode.Encode("THREADS", BarcodeSymbology.Qr, new BarcodeOptions { QrVersion = version });
            return string.Concat(Enumerable.Range(0, pattern.RowCount).Select(pattern.ToModuleString));
        }

        var parallel = Enumerable.Repeat(versions, 8).SelectMany(v => v).AsParallel().AsOrdered()
            .WithDegreeOfParallelism(8).Select(Encode).ToArray();
        var expected = versions.Select(Encode).ToArray();

        for (var i = 0; i < parallel.Length; i++)
            Assert.Equal(expected[i % 40], parallel[i]);
    }

    [Fact]
    public void Non_ascii_text_survives_as_utf8()
    {
        const string value = "Café - 21°C";

        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr);
        Assert.Equal(value, QrDecoder.Decode(pattern).Text);
    }

    [Fact]
    public void Too_much_data_for_the_largest_version_is_rejected()
    {
        var oversized = new string('A', 5000);

        var ex = Assert.Throws<BarcodeException>(
            () => Barcode.Encode(oversized, BarcodeSymbology.Qr));

        Assert.Contains("40", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Too_much_data_for_a_forced_version_is_rejected()
    {
        var ex = Assert.Throws<BarcodeException>(() => Barcode.Encode(
            "This is far more than a version 1 symbol could ever hold, several times over.",
            BarcodeSymbology.Qr, new BarcodeOptions { QrVersion = 1 }));

        Assert.Contains("version 1", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_out_of_range_version_is_rejected()
    {
        Assert.Throws<BarcodeException>(() => Barcode.Encode("TFM", BarcodeSymbology.Qr,
            new BarcodeOptions { QrVersion = 41 }));

        Assert.Throws<BarcodeException>(() => Barcode.Encode("TFM", BarcodeSymbology.Qr,
            new BarcodeOptions { QrVersion = 0 }));
    }
}
