namespace TFM.Barcodes.Symbologies;

/// <summary>
/// EAN-13, EAN-8, UPC-A and UPC-E. One encoder because they are one symbology: UPC-A is an EAN-13
/// whose leading digit is zero, and UPC-E is a UPC-A with runs of zeroes suppressed.
/// </summary>
internal static class EanUpcEncoder
{
    /// <summary>Left-hand digits, odd parity. Indexed by digit.</summary>
    private static readonly ModuleSequence[] LeftOdd = ModuleSequence.AllFromModules(
    [
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011",
    ]);

    /// <summary>Left-hand digits, even parity - the odd pattern reversed.</summary>
    private static readonly ModuleSequence[] LeftEven = ModuleSequence.AllFromModules(
    [
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111",
    ]);

    /// <summary>Right-hand digits - the odd pattern complemented.</summary>
    private static readonly ModuleSequence[] Right = ModuleSequence.AllFromModules(
    [
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100",
    ]);

    /// <summary>
    /// Which of the six left-hand EAN-13 digits use even parity, indexed by the first digit. This
    /// parity pattern is how the thirteenth digit is carried without a thirteenth symbol.
    /// </summary>
    private static readonly string[] Ean13Parity =
    [
        "OOOOOO", "OOEOEE", "OOEEOE", "OOEEEO", "OEOOEE",
        "OEEOOE", "OEEEOO", "OEOEOE", "OEOEEO", "OEEOEO",
    ];

    /// <summary>
    /// UPC-E parity patterns for number system 0, indexed by check digit. Number system 1 uses the
    /// complement.
    /// </summary>
    private static readonly string[] UpcEParity =
    [
        "EEEOOO", "EEOEOO", "EEOOEO", "EEOOOE", "EOEEOO",
        "EOOEEO", "EOOOEE", "EOEOEO", "EOEOOE", "EOOEOE",
    ];

    private static readonly ModuleSequence Guard = ModuleSequence.FromModules("101");
    private static readonly ModuleSequence CentreGuard = ModuleSequence.FromModules("01010");

    /// <summary>UPC-E ends with a six-module stop rather than a centre guard and a right half.</summary>
    private static readonly ModuleSequence UpcEStop = ModuleSequence.FromModules("010101");

    public static BarcodePattern Encode(string value, BarcodeSymbology symbology, BarcodeOptions options)
    {
        var digits = Normalise(value, symbology);

        var builder = symbology switch
        {
            BarcodeSymbology.Ean13 => EncodeHalves(digits.AsSpan(1), Ean13Parity[digits[0] - '0']),
            // A UPC-A is an EAN-13 with a leading zero, whose parity row is all odd.
            BarcodeSymbology.UpcA => EncodeHalves(digits, Ean13Parity[0]),
            BarcodeSymbology.Ean8 => EncodeHalves(digits, "OOOO"),
            BarcodeSymbology.UpcE => EncodeUpcE(digits),
            _ => throw new BarcodeException($"{symbology} is not an EAN or UPC symbology."),
        };

        // Retail symbologies print their digits by convention, so the caption defaults on here.
        var caption = (options.IncludeCaption ?? true) ? Caption(digits, symbology) : null;

        // The specification's quiet zones are asymmetric (EAN-13 wants 11 modules left, 7 right).
        // The larger is used on both sides: compliant, and simpler to lay out.
        return builder.Build(symbology, digits, caption, options.QuietZoneModules ?? 11);
    }

    /// <summary>Validates the digits, then supplies or verifies the check digit.</summary>
    private static string Normalise(string value, BarcodeSymbology symbology)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BarcodeException($"{symbology} cannot encode an empty value.");

        var digits = value.Replace(" ", string.Empty).Replace("-", string.Empty);

        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
                throw new BarcodeException($"{symbology} cannot encode '{c}': digits only.");
        }

        // UPC-E is the odd one out - its check digit belongs to the UPC-A it expands to.
        if (symbology == BarcodeSymbology.UpcE)
            return NormaliseUpcE(digits);

        var full = symbology switch
        {
            BarcodeSymbology.Ean13 => 13,
            BarcodeSymbology.UpcA => 12,
            BarcodeSymbology.Ean8 => 8,
            _ => throw new BarcodeException($"{symbology} is not an EAN or UPC symbology."),
        };

        if (digits.Length == full - 1)
            return $"{digits}{CheckDigit(digits)}";

        if (digits.Length != full)
            throw new BarcodeException(
                $"{symbology} needs {full} digits, or {full - 1} for the check digit to be calculated, but got {digits.Length}.");

        var expected = CheckDigit(digits.AsSpan(..^1));
        if (digits[^1] != expected)
            throw new BarcodeException(
                $"{symbology} check digit is wrong for '{digits}': expected {expected}, got {digits[^1]}.");

        return digits;
    }

    private static string NormaliseUpcE(string digits)
    {
        if (digits.Length is not (6 or 7 or 8))
            throw new BarcodeException(
                $"UPC-E needs 6 digits, 7 with a number system, or 8 with a check digit, but got {digits.Length}.");

        // Fill in the number system when it was left off.
        var body = digits.Length == 6 ? "0" + digits : digits[..7];

        if (body[0] is not ('0' or '1'))
            throw new BarcodeException($"UPC-E number system must be 0 or 1, but got {body[0]}.");

        var expected = CheckDigit(ExpandUpcE(body));

        if (digits.Length == 8 && digits[7] != expected)
            throw new BarcodeException(
                $"UPC-E check digit is wrong for '{digits}': expected {expected}, got {digits[7]}.");

        return $"{body}{expected}";
    }

    /// <summary>
    /// Expands a 7-digit UPC-E body to its UPC-A, without the check digit. The last data digit selects which of the
    /// suppression rules was applied.
    /// </summary>
    internal static string ExpandUpcE(string body)
    {
        var system = body[0];
        var d = body.Substring(1, 6);

        string manufacturer;
        string product;

        switch (d[5])
        {
            case '0':
            case '1':
            case '2':
                manufacturer = $"{d[0]}{d[1]}{d[5]}00";
                product = $"00{d[2]}{d[3]}{d[4]}";
                break;
            case '3':
                manufacturer = $"{d[0]}{d[1]}{d[2]}00";
                product = $"000{d[3]}{d[4]}";
                break;
            case '4':
                manufacturer = $"{d[0]}{d[1]}{d[2]}{d[3]}0";
                product = $"0000{d[4]}";
                break;
            default:
                manufacturer = $"{d[0]}{d[1]}{d[2]}{d[3]}{d[4]}";
                product = $"0000{d[5]}";
                break;
        }

        return $"{system}{manufacturer}{product}";
    }

    /// <summary>The modulo-10 check digit, weighting alternate digits by 3 from the right.</summary>
    internal static char CheckDigit(ReadOnlySpan<char> digits)
    {
        var sum = 0;
        var weight = 3;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            sum += (digits[i] - '0') * weight;
            weight = weight == 3 ? 1 : 3;
        }
        return (char)('0' + ((10 - (sum % 10)) % 10));
    }

    /// <summary>
    /// Guard, left half, centre guard, right half, guard. The parity string says which of the
    /// left-hand digits use the even table, and its length is the length of each half.
    /// </summary>
    private static LinearBuilder EncodeHalves(ReadOnlySpan<char> digits, string parity)
    {
        var builder = new LinearBuilder((digits.Length * 7) + 11);
        builder.Add(Guard);
        AddLeft(ref builder, digits, parity);
        builder.Add(CentreGuard);

        foreach (var digit in digits[parity.Length..])
            builder.Add(Right[digit - '0']);

        builder.Add(Guard);
        return builder;
    }

    /// <summary>Six data digits only, with the parity pattern carrying the check digit.</summary>
    private static LinearBuilder EncodeUpcE(string digits)
    {
        var parity = UpcEParity[digits[7] - '0'];
        if (digits[0] == '1')
            parity = parity.Replace('E', '-').Replace('O', 'E').Replace('-', 'O');

        var builder = new LinearBuilder(51);
        builder.Add(Guard);
        AddLeft(ref builder, digits.AsSpan(1), parity);
        builder.Add(UpcEStop);
        return builder;
    }

    private static void AddLeft(ref LinearBuilder builder, ReadOnlySpan<char> digits, string parity)
    {
        for (var i = 0; i < parity.Length; i++)
            builder.Add((parity[i] == 'E' ? LeftEven : LeftOdd)[digits[i] - '0']);
    }

    /// <summary>Groups the digits the way the symbology conventionally prints them.</summary>
    private static string Caption(string digits, BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.Ean13 => $"{digits[0]} {digits[1..7]} {digits[7..]}",
        BarcodeSymbology.UpcA => $"{digits[0]} {digits[1..6]} {digits[6..11]} {digits[11]}",
        BarcodeSymbology.Ean8 => $"{digits[..4]} {digits[4..]}",
        BarcodeSymbology.UpcE => $"{digits[0]} {digits[1..7]} {digits[7]}",
        _ => digits,
    };
}
