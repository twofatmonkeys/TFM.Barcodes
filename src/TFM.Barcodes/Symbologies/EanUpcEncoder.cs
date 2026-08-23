namespace TFM.Barcodes.Symbologies;

/// <summary>
/// EAN-13, EAN-8, UPC-A and UPC-E. One encoder because they are one symbology: UPC-A is an EAN-13
/// whose leading digit is zero, and UPC-E is a UPC-A with runs of zeroes suppressed.
/// </summary>
internal sealed class EanUpcEncoder : ISymbologyEncoder
{
    private readonly BarcodeSymbology _symbology;

    public EanUpcEncoder(BarcodeSymbology symbology) => _symbology = symbology;

    /// <summary>Left-hand digits, odd parity. Indexed by digit.</summary>
    private static readonly string[] LeftOdd =
    [
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011",
    ];

    /// <summary>Left-hand digits, even parity - the odd pattern reversed.</summary>
    private static readonly string[] LeftEven =
    [
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111",
    ];

    /// <summary>Right-hand digits - the odd pattern complemented.</summary>
    private static readonly string[] Right =
    [
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100",
    ];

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

    private const string Guard = "101";
    private const string CentreGuard = "01010";

    public BarcodePattern Encode(string value, BarcodeOptions options)
    {
        var digits = Normalise(value);

        var builder = _symbology switch
        {
            BarcodeSymbology.Ean13 => EncodeEan13(digits),
            BarcodeSymbology.UpcA => EncodeUpcA(digits),
            BarcodeSymbology.Ean8 => EncodeEan8(digits),
            BarcodeSymbology.UpcE => EncodeUpcE(digits),
            _ => throw new BarcodeException($"{_symbology} is not an EAN or UPC symbology."),
        };

        // Retail symbologies print their digits by convention, so the caption defaults on here.
        var caption = (options.IncludeCaption ?? true) ? Caption(digits) : null;

        // The specification's quiet zones are asymmetric (EAN-13 wants 11 modules left, 7 right).
        // The larger is used on both sides: compliant, and simpler to lay out.
        return builder.Build(_symbology, digits, caption, options.QuietZoneModules ?? 11);
    }

    /// <summary>Validates the digits, then supplies or verifies the check digit.</summary>
    private string Normalise(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new BarcodeException($"{_symbology} cannot encode an empty value.");

        var digits = value.Replace(" ", string.Empty).Replace("-", string.Empty);

        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
                throw new BarcodeException($"{_symbology} cannot encode '{c}': digits only.");
        }

        // UPC-E is the odd one out - its check digit belongs to the UPC-A it expands to.
        if (_symbology == BarcodeSymbology.UpcE)
            return NormaliseUpcE(digits);

        var full = _symbology switch
        {
            BarcodeSymbology.Ean13 => 13,
            BarcodeSymbology.UpcA => 12,
            BarcodeSymbology.Ean8 => 8,
            _ => throw new BarcodeException($"{_symbology} is not an EAN or UPC symbology."),
        };

        if (digits.Length == full - 1)
            return digits + CheckDigit(digits);

        if (digits.Length != full)
            throw new BarcodeException(
                $"{_symbology} needs {full} digits, or {full - 1} for the check digit to be calculated, but got {digits.Length}.");

        var expected = CheckDigit(digits[..^1]);
        if (digits[^1] != expected)
            throw new BarcodeException(
                $"{_symbology} check digit is wrong for '{digits}': expected {expected}, got {digits[^1]}.");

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

        var expected = CheckDigit(ExpandUpcE(body)[..11]);

        if (digits.Length == 8 && digits[7] != expected)
            throw new BarcodeException(
                $"UPC-E check digit is wrong for '{digits}': expected {expected}, got {digits[7]}.");

        return body + expected;
    }

    /// <summary>
    /// Expands a 7-digit UPC-E body to its 12-digit UPC-A. The last data digit selects which of the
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
    internal static char CheckDigit(string digits)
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

    private static LinearBuilder EncodeEan13(string digits)
    {
        var parity = Ean13Parity[digits[0] - '0'];
        var builder = new LinearBuilder().AddModules(Guard);

        for (var i = 0; i < 6; i++)
        {
            var digit = digits[i + 1] - '0';
            builder.AddModules(parity[i] == 'E' ? LeftEven[digit] : LeftOdd[digit]);
        }

        builder.AddModules(CentreGuard);

        for (var i = 7; i < 13; i++)
            builder.AddModules(Right[digits[i] - '0']);

        return builder.AddModules(Guard);
    }

    private static LinearBuilder EncodeUpcA(string digits)
    {
        // A UPC-A is an EAN-13 with a leading zero, whose parity row is all-odd.
        var builder = new LinearBuilder().AddModules(Guard);

        for (var i = 0; i < 6; i++)
            builder.AddModules(LeftOdd[digits[i] - '0']);

        builder.AddModules(CentreGuard);

        for (var i = 6; i < 12; i++)
            builder.AddModules(Right[digits[i] - '0']);

        return builder.AddModules(Guard);
    }

    private static LinearBuilder EncodeEan8(string digits)
    {
        var builder = new LinearBuilder().AddModules(Guard);

        for (var i = 0; i < 4; i++)
            builder.AddModules(LeftOdd[digits[i] - '0']);

        builder.AddModules(CentreGuard);

        for (var i = 4; i < 8; i++)
            builder.AddModules(Right[digits[i] - '0']);

        return builder.AddModules(Guard);
    }

    private static LinearBuilder EncodeUpcE(string digits)
    {
        // Six data digits only, with the parity pattern carrying the check digit.
        var parity = UpcEParity[digits[7] - '0'];
        if (digits[0] == '1')
        {
            var flipped = new char[6];
            for (var i = 0; i < 6; i++)
                flipped[i] = parity[i] == 'E' ? 'O' : 'E';
            parity = new string(flipped);
        }

        var builder = new LinearBuilder().AddModules(Guard);

        for (var i = 0; i < 6; i++)
        {
            var digit = digits[i + 1] - '0';
            builder.AddModules(parity[i] == 'E' ? LeftEven[digit] : LeftOdd[digit]);
        }

        // UPC-E ends with a six-module stop rather than a centre guard and a right half.
        return builder.AddModules("010101");
    }

    /// <summary>Groups the digits the way the symbology conventionally prints them.</summary>
    private string Caption(string digits) => _symbology switch
    {
        BarcodeSymbology.Ean13 => $"{digits[0]} {digits[1..7]} {digits[7..]}",
        BarcodeSymbology.UpcA => $"{digits[0]} {digits[1..6]} {digits[6..11]} {digits[11]}",
        BarcodeSymbology.Ean8 => $"{digits[..4]} {digits[4..]}",
        BarcodeSymbology.UpcE => $"{digits[0]} {digits[1..7]} {digits[7]}",
        _ => digits,
    };
}
