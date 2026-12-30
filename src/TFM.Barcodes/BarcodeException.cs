namespace TFM.Barcodes;

/// <summary>
/// A value could not be encoded as the requested symbology, or a QR logo could not be read. The
/// message names the rule that rejected it, because the caller's next move is to fix the data. Only
/// this library throws it, so its constructors are internal.
/// </summary>
public class BarcodeException : Exception
{
    internal BarcodeException(string message) : base(message) { }

    internal BarcodeException(string message, Exception? innerException) : base(message, innerException) { }
}
