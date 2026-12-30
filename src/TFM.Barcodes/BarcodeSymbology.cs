namespace TFM.Barcodes;

/// <summary>
/// The supported symbologies.
/// </summary>
public enum BarcodeSymbology
{
    /// <summary>Code 128, auto-switching between subsets A, B and C. The general-purpose choice.</summary>
    Code128,

    /// <summary>Code 39. Uppercase letters, digits and <c>- . $ / + % space</c>; widely readable, but wide.</summary>
    Code39,

    /// <summary>Code 93. The denser successor to Code 39, with two mandatory check characters.</summary>
    Code93,

    /// <summary>EAN-13. Thirteen digits; the thirteenth is the check digit.</summary>
    Ean13,

    /// <summary>EAN-8. Eight digits; the eighth is the check digit.</summary>
    Ean8,

    /// <summary>UPC-A. Twelve digits; the twelfth is the check digit.</summary>
    UpcA,

    /// <summary>UPC-E. The eight-digit zero-suppressed form of a UPC-A.</summary>
    UpcE,

    /// <summary>Interleaved 2 of 5. Digits only, always an even count.</summary>
    Itf,

    /// <summary>ITF-14. Interleaved 2 of 5 fixed at fourteen digits, drawn with bearer bars.</summary>
    Itf14,

    /// <summary>Codabar. Digits and <c>- $ : / . +</c>, wrapped in A-D start/stop characters.</summary>
    Codabar,

    /// <summary>QR Code, model 2 (ISO/IEC 18004).</summary>
    Qr,

    /// <summary>
    /// GS1-128. Code 128 carrying GS1 Application Identifiers, written with brackets:
    /// <c>(01)09312345678907(10)ABC123</c>. The brackets are for reading and are not encoded.
    /// </summary>
    Gs1128,
}

/// <summary>QR error-correction level, in ascending order of recoverable damage.</summary>
public enum QrErrorCorrection
{
    /// <summary>Recovers about 7% of the data. The densest option.</summary>
    L = 0,

    /// <summary>Recovers about 15%. The usual default.</summary>
    M = 1,

    /// <summary>Recovers about 25%.</summary>
    Q = 2,

    /// <summary>Recovers about 30%. The most robust, and the largest.</summary>
    H = 3,
}
