using TFM.Barcodes.Symbologies;

namespace TFM.Barcodes;

/// <summary>
/// Encodes values into barcode symbols. This is the whole entry point; the result is a
/// <see cref="BarcodePattern"/> of dark and light modules, which
/// <see cref="BarcodeSvgWriter"/> or <see cref="BarcodePngWriter"/> can turn into an image, or a
/// caller can draw itself.
/// </summary>
public static class Barcode
{
    /// <summary>Encodes a value, throwing when it is not valid for the symbology.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="BarcodeException">
    /// The value cannot be encoded - wrong length, a character outside the set, a bad check digit,
    /// or too much data for the symbology to hold. The message names the rule that rejected it.
    /// </exception>
    public static BarcodePattern Encode(string value, BarcodeSymbology symbology,
        BarcodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(value);

        return EncoderFor(symbology).Encode(value, options ?? BarcodeOptions.Default);
    }

    /// <summary>
    /// Encodes a value, reporting failure instead of throwing. Use this where the value comes from
    /// outside and a bad one is an expected outcome rather than a defect.
    /// </summary>
    public static bool TryEncode(string value, BarcodeSymbology symbology,
        out BarcodePattern? pattern, out string? error, BarcodeOptions? options = null)
    {
        pattern = null;
        error = null;

        if (value is null)
        {
            error = "The value is null.";
            return false;
        }

        try
        {
            pattern = EncoderFor(symbology).Encode(value, options ?? BarcodeOptions.Default);
            return true;
        }
        catch (BarcodeException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static ISymbologyEncoder EncoderFor(BarcodeSymbology symbology) => symbology switch
    {
        BarcodeSymbology.Code128 => new Code128Encoder(),
        BarcodeSymbology.Code39 => new Code39Encoder(),
        BarcodeSymbology.Code93 => new Code93Encoder(),
        BarcodeSymbology.Ean13 or BarcodeSymbology.Ean8
            or BarcodeSymbology.UpcA or BarcodeSymbology.UpcE => new EanUpcEncoder(symbology),
        BarcodeSymbology.Itf or BarcodeSymbology.Itf14 => new ItfEncoder(symbology),
        BarcodeSymbology.Codabar => new CodabarEncoder(),
        BarcodeSymbology.Qr => new QrEncoder(),
        _ => throw new BarcodeException($"{symbology} is not a supported symbology."),
    };
}
