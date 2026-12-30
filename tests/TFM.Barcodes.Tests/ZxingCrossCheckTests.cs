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

    [Fact]
    public void Itf14_with_bearer_bars_decodes_with_ZXing_and_without_them_too()
    {
        // DecodePattern renders with the defaults, bearer bars included.
        var pattern = Barcode.Encode("15400141288718", BarcodeSymbology.Itf14);
        Assert.Equal(pattern.Value, ZxingDecode.DecodePattern(pattern, BarcodeFormat.ITF).Text);

        var narrow = Barcode.Encode("15400141288718", BarcodeSymbology.Itf14, new BarcodeOptions { WideRatio = 2 });
        Assert.Equal(narrow.Value, ZxingDecode.DecodePattern(narrow, BarcodeFormat.ITF).Text);
    }

    [Theory]
    [InlineData(BarcodeSymbology.Itf, BarcodeFormat.ITF, "0123456789")]
    [InlineData(BarcodeSymbology.Code39, BarcodeFormat.CODE_39, "WIKIPEDIA-39")]
    [InlineData(BarcodeSymbology.Codabar, BarcodeFormat.CODABAR, "A$12.34B")]
    public void Three_to_one_symbols_decode_with_ZXing_and_round_trip(BarcodeSymbology symbology, BarcodeFormat format, string value)
    {
        var pattern = Barcode.Encode(value, symbology, new BarcodeOptions { WideRatio = 3 });

        Assert.Equal(value, ZxingDecode.DecodePattern(pattern, format,
            options => options.ReturnCodabarStartEnd = true).Text);
        Assert.Equal(value, LinearDecoder.Decode(pattern).Trim('*'));
    }

    [Theory]
    [MemberData(nameof(Gs1128Tests.Values), MemberType = typeof(Gs1128Tests))]
    public void Gs1128_decodes_with_ZXing(string value, string transmitted)
    {
        var pattern = Barcode.Encode(value, BarcodeSymbology.Gs1128);
        var result = ZxingDecode.DecodePattern(pattern, BarcodeFormat.CODE_128, options => options.AssumeGS1 = true);

        // "]C1" is the identifier a scanner sends to say the symbol is GS1-128.
        Assert.Equal("]C1" + transmitted, result.Text);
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

    [Fact]
    public void A_version_8_level_H_symbol_decodes_with_ZXing()
    {
        // The block table once held 5 here instead of 6. The repo's own decoder held the same wrong
        // number, so only a third-party reader could tell that nothing would scan.
        var value = new string('x', 84);
        var pattern = Barcode.Encode(value, BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });

        Assert.Equal(49, pattern.ModuleCount);
        Assert.Equal(value, ZxingDecode.DecodePattern(pattern, BarcodeFormat.QR_CODE).Text);
    }

    [Theory]
    [InlineData(QrErrorCorrection.L)]
    [InlineData(QrErrorCorrection.M)]
    [InlineData(QrErrorCorrection.Q)]
    [InlineData(QrErrorCorrection.H)]
    public void Every_Qr_version_filled_to_capacity_matches_and_decodes_with_ZXing(QrErrorCorrection level)
    {
        // All forty versions at this level: block layout, alignment, version information, placement
        // and mask choice are each different for every one.
        var zxingLevel = level switch
        {
            QrErrorCorrection.L => ZXing.QrCode.Internal.ErrorCorrectionLevel.L,
            QrErrorCorrection.M => ZXing.QrCode.Internal.ErrorCorrectionLevel.M,
            QrErrorCorrection.Q => ZXing.QrCode.Internal.ErrorCorrectionLevel.Q,
            _ => ZXing.QrCode.Internal.ErrorCorrectionLevel.H,
        };

        for (var version = 1; version <= 40; version++)
        {
            var options = new BarcodeOptions { QrVersion = version, QrErrorCorrection = level };

            // The longest value that fits, found by bisection. 2,953 bytes is QR's limit.
            int fits = 1, tooLong = 2954;
            while (tooLong - fits > 1)
            {
                var middle = (fits + tooLong) / 2;
                if (Barcode.TryEncode(Text(middle), BarcodeSymbology.Qr, out _, out _, options))
                    fits = middle;
                else
                    tooLong = middle;
            }

            var value = Text(fits);
            var pattern = Barcode.Encode(value, BarcodeSymbology.Qr, options);
            var expected = ZXing.QrCode.Internal.Encoder.encode(value, zxingLevel);

            Assert.True(version == expected.Version.VersionNumber, $"Version {version}, {fits} characters: ZXing chose version {expected.Version.VersionNumber}.");
            var bits = new ZXing.Common.BitMatrix(pattern.ModuleCount);
            for (var y = 0; y < pattern.RowCount; y++)
            {
                for (var x = 0; x < pattern.ModuleCount; x++)
                {
                    bits[x, y] = pattern[x, y];
                    Assert.True((expected.Matrix[x, y] == 1) == pattern[x, y], $"Version {version} differs at {x},{y}.");
                }
            }

            Assert.Equal(value, QrDecoder.Decode(pattern).Text);

            // The matrix goes straight to the decoder: finding a large symbol in a picture is a test of
            // ZXing rather than of this.
            Assert.Equal(value, new ZXing.QrCode.Internal.Decoder().decode(bits, null)?.Text);
        }

        static string Text(int length) => string.Create(length, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = (char)('a' + (((i * 7) + (i / 5)) % 26));
        });
    }

    // ---- Styled QR -----------------------------------------------------------------------------
    // Styling trades scanner margin for looks; each of these proves a mode - at its riskiest
    // permitted setting where that matters - still reads with an independent third-party decoder.

    [Fact]
    public void Rounded_modules_at_the_radius_cap_decode_with_ZXing()
    {
        var pattern = Barcode.Encode("STYLED ROUNDED", BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            ModuleShape = QrModuleShape.Rounded,
            CornerRadius = 0.5,
        });

        Assert.Equal("STYLED ROUNDED", result.Text);
    }

    [Fact]
    public void Dot_modules_at_the_scale_floor_decode_with_ZXing()
    {
        var pattern = Barcode.Encode("STYLED DOTS", BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            ModuleShape = QrModuleShape.Dot,
            DotScale = 0.5,
        });

        Assert.Equal("STYLED DOTS", result.Text);
    }

    [Fact]
    public void Connected_modules_decode_with_ZXing()
    {
        var pattern = Barcode.Encode("STYLED CONNECTED", BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            ModuleShape = QrModuleShape.Connected,
        });

        Assert.Equal("STYLED CONNECTED", result.Text);
    }

    [Fact]
    public void Circle_eyes_with_custom_colours_decode_with_ZXing()
    {
        var pattern = Barcode.Encode("STYLED EYES", BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            EyeFrameShape = QrEyeShape.Circle,
            EyeBallShape = QrEyeShape.Circle,
            EyeFrameColor = "#003366",
            EyeBallColor = "#660033",
        });

        Assert.Equal("STYLED EYES", result.Text);
    }

    [Theory]
    [InlineData(QrGradientKind.Linear)]
    [InlineData(QrGradientKind.Radial)]
    public void Dark_gradients_decode_with_ZXing(QrGradientKind kind)
    {
        var pattern = Barcode.Encode("STYLED GRADIENT", BarcodeSymbology.Qr);
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            Gradient = new QrGradient
            {
                StartColor = "#000000",
                EndColor = "#1A1A6E",
                Kind = kind,
                AngleDegrees = 45,
            },
        });

        Assert.Equal("STYLED GRADIENT", result.Text);
    }

    [Fact]
    public void A_logo_with_knockout_at_ecc_h_decodes_with_ZXing()
    {
        var pattern = Barcode.Encode("STYLED LOGO AT ECC H", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            Logo = new QrLogo { Png = TestLogo.Png(), SizeFraction = 0.2, KnockoutPaddingModules = 0.5 },
        });

        Assert.Equal("STYLED LOGO AT ECC H", result.Text);
    }

    [Fact]
    public void The_combined_worst_case_still_decodes_with_ZXing()
    {
        var pattern = Barcode.Encode("EVERYTHING AT ONCE", BarcodeSymbology.Qr,
            new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });
        var result = ZxingDecode.DecodeStyledQr(pattern, new QrStyleOptions
        {
            ModuleShape = QrModuleShape.Dot,
            DotScale = 0.6,
            EyeFrameShape = QrEyeShape.Circle,
            EyeBallShape = QrEyeShape.Circle,
            Gradient = new QrGradient { StartColor = "#000000", EndColor = "#1A1A6E", AngleDegrees = 45 },
            Logo = new QrLogo { Png = TestLogo.Png() },
        });

        Assert.Equal("EVERYTHING AT ONCE", result.Text);
    }

    [Fact]
    public void The_mask_choice_agrees_with_ZXing()
    {
        // Both score masks by ISO/IEC 18004's four rules and take the lowest, so they must agree.
        // A difference means one of the rules is scored wrongly.
        for (var length = 1; length <= 400; length += 3)
        {
            var value = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + ((i * i) + length) % 26)));
            var expected = ZXing.QrCode.Internal.Encoder.encode(value, ZXing.QrCode.Internal.ErrorCorrectionLevel.M);
            var actual = QrDecoder.Decode(Barcode.Encode(value, BarcodeSymbology.Qr));

            Assert.Equal(expected.Version.VersionNumber, actual.Version);
            Assert.True(expected.MaskPattern == actual.Mask,
                $"{length} characters: ZXing chose mask {expected.MaskPattern}, we chose {actual.Mask}.");
        }
    }
}
