namespace TFM.Barcodes.Tests;

/// <summary>
/// Encode, then read the modules back with <see cref="LinearDecoder"/> and check the value
/// survives. This is the main correctness gate for the linear symbologies: it exercises symbol
/// assembly, guards, checksums, parity and interleaving over a broad corpus rather than a handful
/// of hand-picked values.
/// </summary>
public class RoundTripTests
{
    public static TheoryData<string> Code128Values() =>
    [
        "A", "0", "GC-ABCDEF", "12345", "123456", "1234567", "12345678",
        "ABC123456789DEF", "0000000000000000", "Hello, World!",
        "TFM-PAPERWORK-2026", "9", "99", "999", "9999", "99999",
        "a-b-c-d-e-f", "SKU 12345 / BIN 42", "~!@#$%^&*()_+",
        "1234567890123456789012345678901234567890",
    ];

    [Theory]
    [MemberData(nameof(Code128Values))]
    public void Code128_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code128);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("WIKIPEDIA")]
    [InlineData("ABC-123")]
    [InlineData("0")]
    [InlineData("A")]
    [InlineData("TFM PAPERWORK")]
    [InlineData("12345678901234567890")]
    [InlineData("$1.00")]
    [InlineData("A/B+C%D")]
    public void Code39_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code39);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("TEST93")]
    [InlineData("A")]
    [InlineData("0123456789")]
    [InlineData("TFM PAPERWORK 2026")]
    [InlineData("-. $/+%")]
    public void Code93_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code93);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("5901234123457")]
    [InlineData("4006381333931")]
    [InlineData("9310072000909")]
    [InlineData("0000000000000")]
    [InlineData("9780201379624")]
    public void Ean13_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Ean13);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("96385074")]
    [InlineData("55123457")]
    [InlineData("00000000")]
    public void Ean8_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Ean8);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("036000291452")]
    [InlineData("012345678905")]
    [InlineData("000000000000")]
    public void UpcA_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.UpcA);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("01278907")]
    [InlineData("04252614")]
    [InlineData("01234565")]
    public void UpcE_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.UpcE);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("1234")]
    [InlineData("123456")]
    [InlineData("0000")]
    [InlineData("9876543210")]
    public void Itf_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Itf);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("15400141288718")]
    [InlineData("00012345678905")]
    public void Itf14_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Itf14);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("A123456B")]
    [InlineData("A0B")]
    [InlineData("A$12.34B")]
    [InlineData("C1234D")]
    public void Codabar_survives_a_round_trip(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Codabar);
        Assert.Equal(value, LinearDecoder.Decode(pattern));
    }

    [Fact]
    public void An_odd_length_Itf_value_is_padded_and_still_reads_back()
    {
        var pattern = Barcode.Encode("123", BarcodeSymbology.Itf);

        // The pad is a leading zero, which never changes the numeric value.
        Assert.Equal("0123", pattern.Value);
        Assert.Equal("0123", LinearDecoder.Decode(pattern));
    }

    [Fact]
    public void A_Codabar_value_without_guards_is_wrapped_in_the_default_pair()
    {
        var pattern = Barcode.Encode("1234", BarcodeSymbology.Codabar);

        Assert.Equal("A1234B", pattern.Value);
        Assert.Equal("A1234B", LinearDecoder.Decode(pattern));
    }

    [Fact]
    public void Code128_switches_into_subset_C_for_long_digit_runs()
    {
        // Twenty digits in subset B would be twenty symbols; subset C packs them into ten, so the
        // symbol is dramatically narrower. This is the test that would catch the switching logic
        // silently never firing.
        var digits = Barcode.Encode("12345678901234567890", BarcodeSymbology.Code128);
        var letters = Barcode.Encode("ABCDEFGHIJKLMNOPQRST", BarcodeSymbology.Code128);

        Assert.True(digits.ModuleCount < letters.ModuleCount,
            $"Expected the numeric symbol to be narrower, but it was {digits.ModuleCount} against {letters.ModuleCount}.");

        Assert.Equal("12345678901234567890", LinearDecoder.Decode(digits));
    }
}
