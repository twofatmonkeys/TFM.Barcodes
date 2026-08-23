namespace TFM.Barcodes;

/// <summary>
/// A value could not be encoded as the requested symbology. The message always names the value,
/// the symbology and the rule that rejected it, because the caller's next move is to fix the data.
/// </summary>
public class BarcodeException : Exception
{
    public BarcodeException(string message) : base(message) { }

    public BarcodeException(string message, Exception? innerException) : base(message, innerException) { }
}
