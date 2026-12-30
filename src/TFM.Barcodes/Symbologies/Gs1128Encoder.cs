using System.Text;

namespace TFM.Barcodes.Symbologies;

/// <summary>
/// GS1-128: Code 128 carrying GS1 element strings, each an Application Identifier (AI) and its data.
/// </summary>
/// <remarks>
/// <para>
/// Section and table numbers here are from the GS1 General Specifications, Release 26.0. A Function 1
/// symbol after the start character is what makes the symbol GS1-128, and another separates a field
/// from the next one unless its length is predefined.
/// </para>
/// <para>
/// Which AIs exist, and the format of each, is not checked: GS1 adds to that list. What is checked is
/// everything needed for a scanner to split the symbol back into the same fields.
/// </para>
/// </remarks>
internal static class Gs1128Encoder
{
    /// <summary>
    /// Section 5.4.1. GS1 does not say whether separators count as data characters; counting them is
    /// the reading that cannot produce an oversized symbol.
    /// </summary>
    private const int MaxDataCharacters = 48;

    /// <summary>Table 7-20, GS1 AI encodable character set 82.</summary>
    private const string CharacterSet82 =
        "!\"%&'()*+,-./0123456789:;<=>?ABCDEFGHIJKLMNOPQRSTUVWXYZ_abcdefghijklmnopqrstuvwxyz";

    public static BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("GS1-128 cannot encode an empty value.");

        var data = new StringBuilder(value.Length).Append(Code128Encoder.Fnc1);
        var position = 0;
        var needsSeparator = false;

        while (position < value.Length)
        {
            var aiLength = IdentifierAt(value, position);
            if (aiLength == 0)
                throw new BarcodeException(
                    "GS1-128 needs each field to start with an Application Identifier in brackets, such as (01)09312345678907.");

            var ai = value.AsSpan(position + 1, aiLength);
            position += aiLength + 2;

            var end = position;
            while (end < value.Length && IdentifierAt(value, end) == 0)
                end++;

            var field = value.AsSpan(position, end - position);
            position = end;

            Validate(ai, field);

            if (needsSeparator)
                data.Append(Code128Encoder.Fnc1);
            data.Append(ai).Append(field);
            needsSeparator = PredefinedLength(ai) is null;
        }

        var characters = data.Length - 1;   // the opening Function 1 is part of the start pattern
        if (characters > MaxDataCharacters)
            throw new BarcodeException(
                $"GS1-128 holds at most {MaxDataCharacters} characters, counting identifiers and separators, but got {characters}.");

        // The brackets are for the reader's benefit, and Function 1 is never shown.
        var caption = (options.IncludeCaption ?? true) ? value : null;
        return Code128Encoder.Build(data.ToString(), BarcodeSymbology.Gs1128, value, caption,
            options.QuietZoneModules ?? Code128Encoder.QuietZone);
    }

    /// <summary>
    /// The number of digits in the bracketed AI starting here, or 0 when there is not one. Brackets
    /// are also legal in data, so only two to four digits in brackets count.
    /// </summary>
    private static int IdentifierAt(string value, int index)
    {
        if (value[index] != '(')
            return 0;

        var digits = 0;
        while (index + digits + 1 < value.Length && char.IsAsciiDigit(value[index + digits + 1]))
            digits++;

        return digits is >= 2 and <= 4 && index + digits + 1 < value.Length && value[index + digits + 1] == ')'
            ? digits
            : 0;
    }

    /// <summary>
    /// Table 7-6: characters in the whole field, AI included, for the AIs that need no separator, by
    /// their first two digits. Null for every other AI, which has a variable length "even if the
    /// definition of the GS1 Application Identifier specifies a fixed length data field".
    /// </summary>
    /// <remarks>
    /// The table is closed: GS1 says it "will remain unchanged". 04, 14, 18 and 19 are in it although
    /// not yet assigned. 23 is not, whatever older lists say: AI 235 is variable-length.
    /// </remarks>
    internal static int? PredefinedLength(ReadOnlySpan<char> ai) => (((ai[0] - '0') * 10) + (ai[1] - '0')) switch
    {
        0 => 20,
        1 or 2 or 3 => 16,
        4 => 18,
        >= 11 and <= 19 => 8,
        20 => 4,
        >= 31 and <= 36 => 10,
        41 => 16,
        _ => null,
    };

    private static void Validate(ReadOnlySpan<char> ai, ReadOnlySpan<char> field)
    {
        if (field.IsEmpty)
            throw new BarcodeException($"GS1-128 field ({ai}) has no data.");

        var invalid = field.IndexOfAnyExcept(CharacterSet82);
        if (invalid >= 0)
            throw new BarcodeException(
                $"GS1-128 cannot encode '{field[invalid]}' in field ({ai}): it is not in GS1 character set 82.");

        if (PredefinedLength(ai) is not { } total)
            return;

        // Without this, "(310)2001234" would have the right total length but the wrong identifier.
        var aiLength = ai[0] switch { '3' => 4, '4' => 3, _ => 2 };
        if (ai.Length != aiLength)
            throw new BarcodeException($"GS1-128 identifier ({ai}) must have {aiLength} digits.");

        if (ai.Length + field.Length != total)
            throw new BarcodeException(
                $"GS1-128 field ({ai}) needs {total - ai.Length} characters, but got {field.Length}.");

        // Section 7.9: the shipping container code, the trade item numbers and the location numbers
        // end in a modulo-10 check digit. (418) and (419) are unassigned, so they have no rule.
        var hasCheckDigit = ai is "00" or "01" or "02" or "03" || (ai[0] == '4' && ai[2] <= '7');
        if (!hasCheckDigit)
            return;

        if (field.ContainsAnyExceptInRange('0', '9'))
            throw new BarcodeException($"GS1-128 field ({ai}) must be digits only.");

        var expected = EanUpcEncoder.CheckDigit(field[..^1]);
        if (field[^1] != expected)
            throw new BarcodeException(
                $"GS1-128 field ({ai}) check digit is wrong: expected {expected}, got {field[^1]}.");
    }
}
