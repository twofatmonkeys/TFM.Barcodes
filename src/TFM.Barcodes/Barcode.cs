using System.Diagnostics.CodeAnalysis;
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
    /// or too much data for the symbology to hold - or an option is out of range. The message names
    /// the rule that rejected it.
    /// </exception>
    public static BarcodePattern Encode(string value, BarcodeSymbology symbology,
        BarcodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(value);

        options ??= BarcodeOptions.Default;
        options.Validate();

        return symbology switch
        {
            BarcodeSymbology.Code128 => Code128Encoder.Encode(value, options),
            BarcodeSymbology.Gs1128 => Gs1128Encoder.Encode(value, options),
            BarcodeSymbology.Code39 => Code39Encoder.Encode(value, options),
            BarcodeSymbology.Code93 => Code93Encoder.Encode(value, options),
            BarcodeSymbology.Ean13 or BarcodeSymbology.Ean8
                or BarcodeSymbology.UpcA or BarcodeSymbology.UpcE => EanUpcEncoder.Encode(value, symbology, options),
            BarcodeSymbology.Itf or BarcodeSymbology.Itf14 => ItfEncoder.Encode(value, symbology, options),
            BarcodeSymbology.Codabar => CodabarEncoder.Encode(value, options),
            BarcodeSymbology.Qr => QrEncoder.Encode(value, options),
            _ => throw new BarcodeException($"{symbology} is not a supported symbology."),
        };
    }

    /// <summary>
    /// Encodes a value, reporting failure instead of throwing. Use this where the value comes from
    /// outside and a bad one is an expected outcome rather than a defect.
    /// </summary>
    public static bool TryEncode(string? value, BarcodeSymbology symbology,
        [NotNullWhen(true)] out BarcodePattern? pattern, [NotNullWhen(false)] out string? error,
        BarcodeOptions? options = null)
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
            pattern = Encode(value, symbology, options);
            return true;
        }
        catch (BarcodeException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
