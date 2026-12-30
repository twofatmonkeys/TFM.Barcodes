namespace TFM.Barcodes.Tests;

/// <summary>
/// What each symbology refuses, and why. A barcode that encodes bad data silently is worse than
/// one that fails: the failure surfaces at build time, the bad symbol surfaces at the till.
/// </summary>
public class ValidationTests
{
    [Theory]
    [InlineData(BarcodeSymbology.Code128)]
    [InlineData(BarcodeSymbology.Code39)]
    [InlineData(BarcodeSymbology.Code93)]
    [InlineData(BarcodeSymbology.Ean13)]
    [InlineData(BarcodeSymbology.Ean8)]
    [InlineData(BarcodeSymbology.UpcA)]
    [InlineData(BarcodeSymbology.UpcE)]
    [InlineData(BarcodeSymbology.Itf)]
    [InlineData(BarcodeSymbology.Itf14)]
    [InlineData(BarcodeSymbology.Codabar)]
    [InlineData(BarcodeSymbology.Qr)]
    public void Every_symbology_rejects_an_empty_value(BarcodeSymbology symbology)
    {
        Assert.Throws<BarcodeException>(() => Barcode.Encode(string.Empty, symbology));
    }

    [Fact]
    public void A_null_value_is_an_argument_error_not_a_barcode_error()
    {
        Assert.Throws<ArgumentNullException>(() => Barcode.Encode(null!, BarcodeSymbology.Code128));
    }

    [Fact]
    public void Code128_rejects_characters_outside_ascii()
    {
        var ex = Assert.Throws<BarcodeException>(
            () => Barcode.Encode("Café", BarcodeSymbology.Code128));

        Assert.Contains("ASCII", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Code39_rejects_characters_outside_its_set()
    {
        var ex = Assert.Throws<BarcodeException>(
            () => Barcode.Encode("A!B", BarcodeSymbology.Code39));

        Assert.Contains("'!'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Code39_accepts_lowercase_by_folding_it_up()
    {
        // Code 39 has no lowercase, so folding is the useful behaviour - but the value the pattern
        // reports has to be the folded one, or the caption would lie about what was encoded.
        var pattern = Barcode.Encode("abc", BarcodeSymbology.Code39);

        Assert.Equal("ABC", pattern.Value);
        Assert.Equal("ABC", LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "5901234123456")]
    [InlineData(BarcodeSymbology.Ean8, "96385075")]
    [InlineData(BarcodeSymbology.UpcA, "036000291453")]
    [InlineData(BarcodeSymbology.Itf14, "15400141288711")]
    public void A_wrong_check_digit_is_rejected_and_the_message_names_the_right_one(
        BarcodeSymbology symbology, string value)
    {
        var ex = Assert.Throws<BarcodeException>(() => Barcode.Encode(value, symbology));

        Assert.Contains("check digit", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expected", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "590123412345", "5901234123457")]
    [InlineData(BarcodeSymbology.Ean8, "9638507", "96385074")]
    [InlineData(BarcodeSymbology.UpcA, "03600029145", "036000291452")]
    [InlineData(BarcodeSymbology.Itf14, "1540014128871", "15400141288718")]
    public void A_missing_check_digit_is_calculated(
        BarcodeSymbology symbology, string value, string expected)
    {
        var pattern = Barcode.Encode(value, symbology);

        Assert.Equal(expected, pattern.Value);
        Assert.Equal(expected, LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "123")]
    [InlineData(BarcodeSymbology.Ean13, "59012341234567")]
    [InlineData(BarcodeSymbology.Ean8, "123")]
    [InlineData(BarcodeSymbology.UpcA, "1")]
    [InlineData(BarcodeSymbology.Itf14, "123")]
    public void A_wrong_length_is_rejected(BarcodeSymbology symbology, string value)
    {
        var ex = Assert.Throws<BarcodeException>(() => Barcode.Encode(value, symbology));
        Assert.Contains("digits", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "59012341234A")]
    [InlineData(BarcodeSymbology.Itf, "12A4")]
    public void A_non_digit_is_rejected_by_the_numeric_symbologies(
        BarcodeSymbology symbology, string value)
    {
        var ex = Assert.Throws<BarcodeException>(() => Barcode.Encode(value, symbology));
        Assert.Contains("digits only", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UpcE_rejects_a_number_system_other_than_zero_or_one()
    {
        var ex = Assert.Throws<BarcodeException>(
            () => Barcode.Encode("2123456", BarcodeSymbology.UpcE));

        Assert.Contains("number system", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Codabar_rejects_a_guard_character_in_the_body()
    {
        var ex = Assert.Throws<BarcodeException>(
            () => Barcode.Encode("A12B34C", BarcodeSymbology.Codabar));

        Assert.Contains("Codabar", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Separators_in_a_numeric_value_are_ignored()
    {
        // Catalogue data arrives with spaces and hyphens in it more often than not.
        var spaced = Barcode.Encode("5 901234 123457", BarcodeSymbology.Ean13);
        var hyphenated = Barcode.Encode("5-901234-123457", BarcodeSymbology.Ean13);

        Assert.Equal("5901234123457", spaced.Value);
        Assert.Equal("5901234123457", hyphenated.Value);
    }

    [Fact]
    public void TryEncode_reports_the_failure_instead_of_throwing()
    {
        var ok = Barcode.TryEncode("5901234123456", BarcodeSymbology.Ean13,
            out var pattern, out var error);

        Assert.False(ok);
        Assert.Null(pattern);
        Assert.NotNull(error);
        Assert.Contains("check digit", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryEncode_returns_the_pattern_on_success()
    {
        var ok = Barcode.TryEncode("5901234123457", BarcodeSymbology.Ean13,
            out var pattern, out var error);

        Assert.True(ok);
        Assert.NotNull(pattern);
        Assert.Null(error);
        Assert.Equal("5901234123457", pattern.Value);
    }

    [Fact]
    public void TryEncode_handles_null_without_throwing()
    {
        Assert.False(Barcode.TryEncode(null!, BarcodeSymbology.Code128, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void An_index_outside_the_grid_is_rejected()
    {
        var pattern = Barcode.Encode("TEST", BarcodeSymbology.Code128);

        Assert.Throws<ArgumentOutOfRangeException>(() => pattern[-1, 0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => pattern[pattern.ModuleCount, 0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => pattern[0, 1]);
    }

    // ---- captions ------------------------------------------------------------------------------

    [Theory]
    [InlineData(BarcodeSymbology.Ean13, "5901234123457")]
    [InlineData(BarcodeSymbology.Ean8, "96385074")]
    [InlineData(BarcodeSymbology.UpcA, "036000291452")]
    [InlineData(BarcodeSymbology.UpcE, "01278907")]
    [InlineData(BarcodeSymbology.Itf14, "15400141288718")]
    public void The_retail_symbologies_caption_themselves_by_default(
        BarcodeSymbology symbology, string value)
    {
        var pattern = Barcode.Encode(value, symbology);

        Assert.NotNull(pattern.Caption);
        Assert.Equal(value, pattern.Caption!.Replace(" ", string.Empty));
    }

    [Theory]
    [InlineData(BarcodeSymbology.Code128, "ABC123")]
    [InlineData(BarcodeSymbology.Code39, "ABC123")]
    [InlineData(BarcodeSymbology.Code93, "ABC123")]
    [InlineData(BarcodeSymbology.Itf, "1234")]
    [InlineData(BarcodeSymbology.Codabar, "A123B")]
    [InlineData(BarcodeSymbology.Qr, "ABC123")]
    public void Everything_else_has_no_caption_unless_asked(
        BarcodeSymbology symbology, string value)
    {
        Assert.Null(Barcode.Encode(value, symbology).Caption);

        var captioned = Barcode.Encode(value, symbology,
            new BarcodeOptions { IncludeCaption = true });

        Assert.NotNull(captioned.Caption);
    }

    [Fact]
    public void A_retail_caption_can_be_switched_off()
    {
        var pattern = Barcode.Encode("5901234123457", BarcodeSymbology.Ean13,
            new BarcodeOptions { IncludeCaption = false });

        Assert.Null(pattern.Caption);
    }

    [Fact]
    public void The_Ean13_caption_is_grouped_the_way_the_symbology_prints_it()
    {
        var pattern = Barcode.Encode("5901234123457", BarcodeSymbology.Ean13);
        Assert.Equal("5 901234 123457", pattern.Caption);
    }

    [Fact]
    public void A_Code39_caption_carries_the_delimiters_it_is_conventionally_shown_with()
    {
        var pattern = Barcode.Encode("WIKI", BarcodeSymbology.Code39,
            new BarcodeOptions { IncludeCaption = true });

        Assert.Equal("*WIKI*", pattern.Caption);
    }

    // ---- options -------------------------------------------------------------------------------

    [Fact]
    public void The_quiet_zone_can_be_overridden()
    {
        var standard = Barcode.Encode("TEST", BarcodeSymbology.Code128);
        var wider = Barcode.Encode("TEST", BarcodeSymbology.Code128,
            new BarcodeOptions { QuietZoneModules = 20 });

        Assert.Equal(10, standard.QuietZoneModules);
        Assert.Equal(20, wider.QuietZoneModules);

        // The quiet zone is metadata, not modules - the symbol itself is unchanged.
        Assert.Equal(standard.ModuleCount, wider.ModuleCount);
    }

    [Fact]
    public void The_optional_Code39_checksum_is_appended_when_asked()
    {
        var plain = Barcode.Encode("WIKI", BarcodeSymbology.Code39);
        var checked39 = Barcode.Encode("WIKI", BarcodeSymbology.Code39,
            new BarcodeOptions { AppendChecksum = true });

        Assert.Equal("WIKI", plain.Value);
        Assert.Equal(5, checked39.Value.Length);
        Assert.StartsWith("WIKI", checked39.Value, StringComparison.Ordinal);

        // Whatever the check character is, the symbol still has to read back as what it says.
        Assert.Equal(checked39.Value, LinearDecoder.Decode(checked39));
    }

    [Fact]
    public void An_unsupported_symbology_value_is_rejected()
    {
        Assert.Throws<BarcodeException>(
            () => Barcode.Encode("TEST", (BarcodeSymbology)999));
    }

    [Theory]
    [InlineData(BarcodeSymbology.Itf, "-")]
    [InlineData(BarcodeSymbology.Itf, "- -")]
    [InlineData(BarcodeSymbology.Ean13, "-")]
    [InlineData(BarcodeSymbology.Codabar, "AB")]
    [InlineData(BarcodeSymbology.Codabar, "cd")]
    public void A_value_with_no_data_left_after_normalising_is_rejected(BarcodeSymbology symbology, string value)
    {
        Assert.Throws<BarcodeException>(() => Barcode.Encode(value, symbology));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void A_wide_ratio_other_than_two_or_three_is_rejected_for_every_symbology(int ratio)
    {
        var options = new BarcodeOptions { WideRatio = ratio };

        Assert.Throws<BarcodeException>(() => Barcode.Encode("1234", BarcodeSymbology.Itf, options));
        Assert.Throws<BarcodeException>(() => Barcode.Encode("1234", BarcodeSymbology.Qr, options));
    }

    [Fact]
    public void The_wide_ratio_is_ignored_where_there_are_no_wide_elements()
    {
        Assert.Equal(
            Barcode.Encode("TEST", BarcodeSymbology.Code128).ToModuleString(),
            Barcode.Encode("TEST", BarcodeSymbology.Code128, new BarcodeOptions { WideRatio = 3 }).ToModuleString());
    }

    [Theory]
    [InlineData(BarcodeSymbology.Qr, "Qr 21x21, quiet zone 4")]
    [InlineData(BarcodeSymbology.Code39, "Code39 116 modules, quiet zone 10")]
    public void ToString_describes_the_symbol_without_its_value(BarcodeSymbology symbology, string expected)
    {
        // A QR code is often a link with a token in it, and this ends up in logs.
        Assert.Equal(expected, Barcode.Encode("SECRET1", symbology).ToString());
    }

    [Fact]
    public void A_negative_quiet_zone_is_rejected()
    {
        var ex = Assert.Throws<BarcodeException>(() => Barcode.Encode("TEST", BarcodeSymbology.Code128,
            new BarcodeOptions { QuietZoneModules = -1 }));
        Assert.Contains("uiet zone", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_very_long_Code128_value_keeps_a_correct_checksum()
    {
        // Position-weighted sums pass the 32-bit limit somewhere past 6,000 symbols.
        var value = new string('z', 20_000);
        Assert.Equal(value, LinearDecoder.Decode(Barcode.Encode(value, BarcodeSymbology.Code128)));
    }

    [Fact]
    public void Qr_rejects_text_that_is_not_valid_unicode()
    {
        // Half of a surrogate pair. Encoding U+FFFD in its place would make a symbol that scans, but
        // as different data. (These cannot be theory arguments: an attribute stores text as UTF-8,
        // which makes the same replacement.)
        foreach (var value in new[] { "a\uD83Db", "\uDE00", "a\uD83D" })
            Assert.Throws<BarcodeException>(() => Barcode.Encode(value, BarcodeSymbology.Qr));

        Assert.Equal("a\uD83D\uDE00b", QrDecoder.Decode(Barcode.Encode("a\uD83D\uDE00b", BarcodeSymbology.Qr)).Text);
    }
}
