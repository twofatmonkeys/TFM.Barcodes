namespace TFM.Barcodes.Tests;

/// <summary>
/// GS1-128 against the GS1 General Specifications, Release 26.0. The section and table numbers are
/// from there.
/// </summary>
public class Gs1128Tests
{
    /// <summary>A bracketed value, and what a scanner sends for it: \u001D is Function 1.</summary>
    public static TheoryData<string, string> Values => new()
    {
        { "(01)09312345678907", "0109312345678907" },
        { "(00)393123450000000013", "00393123450000000013" },

        // Predefined length, so no separator; then variable, so one; then the last, so none.
        { "(01)09312345678907(17)271231(10)ABC123", "010931234567890717271231" + "10ABC123" },
        { "(10)ABC123(01)09312345678907", "10ABC123\u001D0109312345678907" },
        { "(10)ABC123(21)9876", "10ABC123\u001D219876" },

        // Three and four digit identifiers.
        { "(414)9312345678907(3102)001250", "4149312345678907" + "3102001250" },
        { "(400)PO-77/A(420)4000", "400PO-77/A\u001D4204000" },

        // An odd number of digits before the separator, and lower case, need code set B.
        { "(21)12345(10)abc", "2112345\u001D10abc" },

        // Brackets are legal in data unless they look like an identifier.
        { "(10)A(1)B(X)(12345)", "10A(1)B(X)(12345)" },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void A_value_reads_back_with_separators_only_where_needed(string value, string transmitted)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Gs1128);

        Assert.Equal(transmitted, LinearDecoder.Decode(pattern));
        Assert.Equal(value, pattern.Value);
        Assert.Equal(10, pattern.QuietZoneModules);
    }

    [Fact]
    public void The_caption_shows_the_brackets_and_can_be_switched_off()
    {
        const string value = "(10)ABC(21)1";

        Assert.Equal(value, Barcode.Encode(value, BarcodeSymbology.Gs1128).Caption);
        Assert.Null(Barcode.Encode(value, BarcodeSymbology.Gs1128, new BarcodeOptions { IncludeCaption = false }).Caption);
    }

    [Fact]
    public void The_predefined_lengths_are_exactly_those_in_table_7_6()
    {
        // The whole table: first two digits, and total characters including the identifier.
        var table = new Dictionary<string, int>
        {
            ["00"] = 20, ["01"] = 16, ["02"] = 16, ["03"] = 16, ["04"] = 18,
            ["11"] = 8, ["12"] = 8, ["13"] = 8, ["14"] = 8, ["15"] = 8,
            ["16"] = 8, ["17"] = 8, ["18"] = 8, ["19"] = 8, ["20"] = 4,
            ["31"] = 10, ["32"] = 10, ["33"] = 10, ["34"] = 10, ["35"] = 10,
            ["36"] = 10, ["41"] = 16,
        };
        Assert.Equal(22, table.Count);

        for (var prefix = 0; prefix < 100; prefix++)
        {
            var ai = prefix.ToString("D2");
            int? expected = table.TryGetValue(ai, out var length) ? length : null;
            Assert.Equal(expected, TFM.Barcodes.Symbologies.Gs1128Encoder.PredefinedLength(ai));
        }
    }

    [Fact]
    public void Identifier_235_is_separated_although_some_lists_treat_23_as_fixed_length()
    {
        var pattern = Barcode.Encode("(235)TPX1(10)A", BarcodeSymbology.Gs1128);

        Assert.Equal("235TPX1\u001D10A", LinearDecoder.Decode(pattern));
    }

    [Theory]
    [InlineData("(04)1234567890123456")]
    [InlineData("(14)123456")]
    [InlineData("(18)123456")]
    [InlineData("(19)123456")]
    public void Unassigned_identifiers_in_the_table_are_checked_for_length_only(string value)
    {
        var next = Barcode.Encode(value + "(10)A", BarcodeSymbology.Gs1128);
        Assert.DoesNotContain('\u001D', LinearDecoder.Decode(next));

        Assert.Throws<BarcodeException>(() => Barcode.Encode(value + "7", BarcodeSymbology.Gs1128));
    }

    [Theory]
    [InlineData("09312345678907")]            // no brackets
    [InlineData("X(01)09312345678907")]       // data before the first identifier
    [InlineData("(1)ABC")]                    // identifiers have two to four digits
    [InlineData("(12345)ABC")]
    [InlineData("(1A)ABC")]
    [InlineData("(10")]
    [InlineData("(10)")]                      // no data
    [InlineData("(10)(21)5")]
    [InlineData("(01)0931234567890")]         // one digit short
    [InlineData("(01)09312345678900")]        // wrong check digit
    [InlineData("(00)393123450000000012")]
    [InlineData("(410)9312345678900")]
    [InlineData("(01)0931234567890A")]
    [InlineData("(310)2001234")]              // right length in all, but the identifier is short
    [InlineData("(41)49312345678907")]
    [InlineData("(10)A B")]                   // outside character set 82
    [InlineData("(10)A#B")]
    [InlineData("(10)caf\u00E9")]
    [InlineData("(10)A\u001DB")]
    public void A_malformed_value_is_rejected(string value) =>
        Assert.Throws<BarcodeException>(() => Barcode.Encode(value, BarcodeSymbology.Gs1128));

    [Fact]
    public void At_most_48_characters_fit_counting_identifiers_and_separators()
    {
        // (10) and its data, a separator, then (21) and its data.
        var most = $"(10){new string('A', 20)}(21){new string('B', 23)}";

        Assert.Equal(48, LinearDecoder.Decode(Barcode.Encode(most, BarcodeSymbology.Gs1128)).Length);
        Assert.Throws<BarcodeException>(() => Barcode.Encode(most + "B", BarcodeSymbology.Gs1128));
    }

    [Theory]
    [InlineData("(01)09312345678907", 105)]   // four or more digits, identifier included: code set C
    [InlineData("(10)12", 105)]
    [InlineData("(10)A", 104)]                // otherwise B
    public void The_start_character_follows_section_5_4_3_7(string value, int start) =>
        Assert.Equal(start, LinearDecoder.Code128SymbolValues(Barcode.Encode(value, BarcodeSymbology.Gs1128))[0]);
}
