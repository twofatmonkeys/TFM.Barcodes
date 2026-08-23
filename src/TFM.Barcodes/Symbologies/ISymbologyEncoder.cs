namespace TFM.Barcodes.Symbologies;

/// <summary>
/// One symbology's encoder. Implementations validate the value themselves and throw
/// <see cref="BarcodeException"/> with a message naming the rule that rejected it.
/// </summary>
internal interface ISymbologyEncoder
{
    BarcodePattern Encode(string value, BarcodeOptions options);
}
