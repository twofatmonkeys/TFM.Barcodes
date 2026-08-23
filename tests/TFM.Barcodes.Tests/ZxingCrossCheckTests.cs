using ZXing;

namespace TFM.Barcodes.Tests;

/// <summary>
/// Every symbology, rendered to PNG and read back by ZXing.Net through <see cref="ZxingDecode"/>.
/// </summary>
/// <remarks>
/// This is the only test class whose reference tables were not typed in by this repo's author,
/// which is precisely its value: agreement here means the encoders agree with an implementation
/// that shares nothing with them - not the tables, not the assembly code, not the author.
/// </remarks>
public class ZxingCrossCheckTests
{
    [Theory]
    [MemberData(nameof(RoundTripTests.Code128Values), MemberType = typeof(RoundTripTests))]
    public void Code128_decodes_with_ZXing(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code128);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.CODE_128);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("WIKIPEDIA")]
    [InlineData("ABC-123")]
    [InlineData("0")]
    [InlineData("A")]
    [InlineData("TFM PAPERWORK")]
    [InlineData("12345678901234567890")]
    [InlineData("$1.00")]
    [InlineData("A+1/2%3")]
    public void Code39_decodes_with_ZXing(string value)
    {
        // The last value covers the / + % characters without forming letter pairs like "/B" or
        // "+C", which ZXing silently rewrites as Code 39 extended-mode escapes.
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code39);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.CODE_39);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("TEST93")]
    [InlineData("A")]
    [InlineData("0123456789")]
    [InlineData("TFM PAPERWORK 2026")]
    [InlineData("-. $/+%")]
    public void Code93_decodes_with_ZXing(string value)
    {
        // ZXing strips the two check characters, so its text matches Value directly.
        var pattern = Barcode.Encode(value, BarcodeSymbology.Code93);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.CODE_93);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("5901234123457")]
    [InlineData("4006381333931")]
    [InlineData("9310072000909")]
    [InlineData("0000000000000")]
    [InlineData("9780201379624")]
    public void Ean13_decodes_with_ZXing(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Ean13);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.EAN_13);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("96385074")]
    [InlineData("55123457")]
    [InlineData("00000000")]
    public void Ean8_decodes_with_ZXing(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Ean8);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.EAN_8);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("036000291452")]
    [InlineData("012345678905")]
    [InlineData("000000000000")]
    public void UpcA_decodes_with_ZXing(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.UpcA);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.UPC_A);

        // Some ZXing versions report UPC-A through their EAN-13 reader with a leading zero;
        // normalise that one representational difference before the exact comparison.
        var text = result.Text;
        if (text.Length == 13 && text[0] == '0')
            text = text[1..];

        Assert.Equal(pattern.Value, text);
    }

    [Theory]
    [InlineData("01278907")]
    [InlineData("04252614")]
    [InlineData("01234565")]
    public void UpcE_decodes_with_ZXing(string value)
    {
        // ZXing returns the compressed eight-digit form - number system, six digits, check digit -
        // which is exactly what Value holds.
        var pattern = Barcode.Encode(value, BarcodeSymbology.UpcE);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.UPC_E);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("123456")]
    [InlineData("0123456789")]
    [InlineData("12345678901234")]
    public void Itf_decodes_with_ZXing(string value)
    {
        // ZXing's ITF reader only accepts lengths 6, 8, 10, 12 and 14 by default - a false-positive
        // guard, not a symbology rule - so the values here stay inside that set rather than
        // fighting it with AllowedLengths.
        var pattern = Barcode.Encode(value, BarcodeSymbology.Itf);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.ITF);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("15400141288718")]
    [InlineData("00012345678905")]
    public void Itf14_decodes_with_ZXing(string value)
    {
        // ZXing has no separate ITF-14 format; a 14-digit ITF symbol is decoded as plain ITF.
        var pattern = Barcode.Encode(value, BarcodeSymbology.Itf14);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.ITF);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [InlineData("A123456B")]
    [InlineData("A$12.34B")]
    [InlineData("C1234D")]
    public void Codabar_decodes_with_ZXing(string value)
    {
        // Value includes the A-D guards, so ask ZXing to keep them too. Single-character payloads
        // are avoided: ZXing's Codabar reader rejects very short symbols as likely false positives.
        var pattern = Barcode.Encode(value, BarcodeSymbology.Codabar);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.CODABAR,
            options => options.ReturnCodabarStartEnd = true);

        Assert.Equal(pattern.Value, result.Text);
    }

    [Theory]
    [MemberData(nameof(QrTests.Values), MemberType = typeof(QrTests))]
    public void Qr_decodes_with_ZXing(string value)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.QR_CODE);

        Assert.Equal(value, result.Text);
    }

    [Fact]
    public void Non_ascii_Qr_decodes_with_ZXing_as_utf8()
    {
        // The encoder writes byte mode as UTF-8 without an ECI header, and ZXing's charset guesser
        // can legitimately read headerless bytes as ISO-8859-1, so the hint pins the charset. That
        // is a reader configuration matter, not an encoding defect.
        const string value = "Café - 21°C";

        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.QR_CODE,
            options => options.CharacterSet = "UTF-8");

        Assert.Equal(value, result.Text);
    }

    [Theory]
    [InlineData(QrErrorCorrection.L)]
    [InlineData(QrErrorCorrection.M)]
    [InlineData(QrErrorCorrection.Q)]
    [InlineData(QrErrorCorrection.H)]
    public void Every_Qr_error_correction_level_decodes_with_ZXing(QrErrorCorrection level)
    {
        var pattern = Barcode.Encode("TFM PAPERWORK", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = level });

        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.QR_CODE);

        Assert.Equal("TFM PAPERWORK", result.Text);
    }
}
