using System.Buffers;
using System.Text;

namespace TFM.Barcodes.Symbologies;

/// <summary>
/// QR Code model 2, per ISO/IEC 18004.
/// </summary>
/// <remarks>
/// <para>The pipeline is the one the specification lays out, in order:</para>
/// <list type="number">
/// <item>pick the densest mode the whole value fits (numeric, alphanumeric, or raw bytes);</item>
/// <item>pick the smallest version whose capacity at the chosen correction level holds it;</item>
/// <item>build the bit stream - mode indicator, character count, data, terminator, pad bytes;</item>
/// <item>split into blocks, compute Reed-Solomon parity over GF(256), interleave;</item>
/// <item>draw the function patterns, snake the data through the free modules;</item>
/// <item>try all eight masks and keep whichever scores the fewest penalty points.</item>
/// </list>
/// <para>
/// Mode is chosen once for the whole value rather than segmented per run. Optimal segmentation
/// would occasionally drop a version, but it is a refinement, not a correctness matter - a
/// single-mode symbol is fully conformant and every reader handles it.
/// </para>
/// <para>
/// Text outside ASCII is written as UTF-8 with no marker saying so, because older readers mishandle
/// the marker (ECI) and current ones detect UTF-8 for themselves.
/// </para>
/// </remarks>
internal static class QrEncoder
{
    private const int MinVersion = 1;
    private const int MaxVersion = 40;

    /// <summary>The specification's minimum quiet zone for QR is four modules on every side.</summary>
    private const int QuietZone = 4;

    private const string AlphanumericCharset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    private static readonly SearchValues<char> Alphanumeric = SearchValues.Create(AlphanumericCharset);

    /// <summary>Throws on text that is not valid Unicode, rather than encoding U+FFFD in its place.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Error-correction codewords per block, indexed by [level][version].</summary>
    private static readonly sbyte[][] EccCodewordsPerBlock =
    [
        // L
        [-1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        // M
        [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        // Q
        [-1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        // H
        [-1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];

    /// <summary>Error-correction block count, indexed by [level][version].</summary>
    private static readonly sbyte[][] EccBlockCount =
    [
        // L
        [-1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        // M
        [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        // Q
        [-1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        // H
        [-1, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    public static BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("QR cannot encode an empty value.");

        var ecc = (int)options.QrErrorCorrection;
        if (ecc is < 0 or > 3)
            throw new BarcodeException($"QR error correction level {options.QrErrorCorrection} is not valid.");

        var mode = ChooseMode(value);
        var count = mode == QrMode.Byte ? Utf8Length(value) : value.Length;
        var version = ChooseVersion(value.Length, count, mode, ecc, options.QrVersion);

        Span<byte> data = stackalloc byte[GetDataCodewords(version, ecc)];
        BuildBitStream(value, mode, count, version, data);

        Span<byte> codewords = stackalloc byte[GetRawDataModules(version) / 8];
        AddErrorCorrection(data, version, ecc, codewords);

        var rows = QrTemplate.ForVersion(version).Draw(codewords, ecc);
        var size = QrTemplate.SizeOf(version);

        // QR carries its own data; a caption would be redundant, so it is off unless asked for.
        var caption = options.IncludeCaption == true ? value : null;

        return new BarcodePattern(BarcodeSymbology.Qr, value, rows, size, size, caption,
            options.QuietZoneModules ?? QuietZone);
    }

    // ---- mode and version ----------------------------------------------------------------------

    private enum QrMode { Numeric, Alphanumeric, Byte }

    private static QrMode ChooseMode(string value)
    {
        if (!value.AsSpan().ContainsAnyExceptInRange('0', '9')) return QrMode.Numeric;
        if (!value.AsSpan().ContainsAnyExcept(Alphanumeric)) return QrMode.Alphanumeric;
        return QrMode.Byte;
    }

    private static int Utf8Length(string value)
    {
        try
        {
            return StrictUtf8.GetByteCount(value);
        }
        catch (EncoderFallbackException ex)
        {
            throw new BarcodeException(
                $"QR cannot encode the text: it is not valid Unicode at index {ex.Index} (half of a surrogate pair).", ex);
        }
    }

    private static int ChooseVersion(int characters, int count, QrMode mode, int ecc, int? requested)
    {
        if (requested.HasValue)
        {
            var v = requested.Value;
            if (v is < MinVersion or > MaxVersion)
                throw new BarcodeException($"QR version must be between {MinVersion} and {MaxVersion}, but got {v}.");

            if (BitLength(count, mode, v) > GetDataCodewords(v, ecc) * 8)
                throw new BarcodeException(
                    $"QR version {v} at level {(QrErrorCorrection)ecc} cannot hold {characters} characters.");

            return v;
        }

        for (var v = MinVersion; v <= MaxVersion; v++)
        {
            if (BitLength(count, mode, v) <= GetDataCodewords(v, ecc) * 8)
                return v;
        }

        throw new BarcodeException(
            $"QR cannot hold {characters} characters at level {(QrErrorCorrection)ecc}: the largest version (40) is too small.");
    }

    /// <summary>Bits needed for mode indicator, character count and payload at this version.</summary>
    private static int BitLength(int count, QrMode mode, int version)
    {
        var payload = mode switch
        {
            // Three digits pack into 10 bits; the remainder takes 7 bits for two or 4 for one.
            QrMode.Numeric => ((count / 3) * 10) + ((count % 3) switch { 1 => 4, 2 => 7, _ => 0 }),
            // Two characters pack into 11 bits; a trailing single takes 6.
            QrMode.Alphanumeric => ((count / 2) * 11) + ((count % 2) * 6),
            _ => count * 8,
        };

        return 4 + CharCountBits(mode, version) + payload;
    }

    private static int CharCountBits(QrMode mode, int version) => mode switch
    {
        QrMode.Numeric => version <= 9 ? 10 : version <= 26 ? 12 : 14,
        QrMode.Alphanumeric => version <= 9 ? 9 : version <= 26 ? 11 : 13,
        _ => version <= 9 ? 8 : 16,
    };

    // ---- bit stream ----------------------------------------------------------------------------

    /// <summary>Fills <paramref name="codewords"/>, which is exactly the capacity of the symbol.</summary>
    private static void BuildBitStream(string value, QrMode mode, int count, int version, Span<byte> codewords)
    {
        var bits = new BitWriter(codewords);
        bits.Append(mode switch { QrMode.Numeric => 1, QrMode.Alphanumeric => 2, _ => 4 }, 4);
        bits.Append(count, CharCountBits(mode, version));

        switch (mode)
        {
            case QrMode.Numeric:
                for (var i = 0; i < value.Length; i += 3)
                {
                    var chunk = 0;
                    var run = Math.Min(3, value.Length - i);
                    for (var j = 0; j < run; j++)
                        chunk = (chunk * 10) + (value[i + j] - '0');
                    bits.Append(chunk, (run * 3) + 1);
                }
                break;

            case QrMode.Alphanumeric:
                var last = value.Length - 1;
                for (var i = 0; i < last; i += 2)
                    bits.Append((AlphanumericValue(value[i]) * 45) + AlphanumericValue(value[i + 1]), 11);
                if (value.Length % 2 == 1)
                    bits.Append(AlphanumericValue(value[last]), 6);
                break;

            default:
                Span<byte> utf8 = stackalloc byte[count];
                StrictUtf8.GetBytes(value, utf8);
                foreach (var b in utf8)
                    bits.Append(b, 8);
                break;
        }

        // Terminator: up to four zero bits, or fewer if the stream is nearly full. Then pad to a
        // whole byte and alternate the two specified pad codewords.
        bits.Append(0, Math.Min(4, (codewords.Length * 8) - bits.Length));
        bits.Append(0, (8 - (bits.Length % 8)) % 8);

        for (var pad = 0xEC; bits.Length < codewords.Length * 8; pad ^= 0xEC ^ 0x11)
            bits.Append(pad, 8);
    }

    private static int AlphanumericValue(char c) => c switch
    {
        <= '9' and >= '0' => c - '0',
        <= 'Z' and >= 'A' => c - 'A' + 10,
        _ => AlphanumericCharset.IndexOf(c),
    };

    /// <summary>Writes a big-endian bit stream into a span that is already clear.</summary>
    private ref struct BitWriter(Span<byte> destination)
    {
        private readonly Span<byte> _destination = destination;
        private uint _pending;       // bits not yet written, in the low end
        private int _pendingCount;   // always under 8 between calls
        private int _written;

        public readonly int Length => (_written * 8) + _pendingCount;

        /// <summary>Appends up to 16 bits.</summary>
        public void Append(int value, int bits)
        {
            _pending = (_pending << bits) | (uint)value;
            _pendingCount += bits;
            while (_pendingCount >= 8)
            {
                _pendingCount -= 8;
                _destination[_written++] = (byte)(_pending >> _pendingCount);
            }
        }
    }

    // ---- capacity ------------------------------------------------------------------------------

    /// <summary>Modules available for data and error correction, once function patterns are removed.</summary>
    private static int GetRawDataModules(int version)
    {
        var result = ((16 * version) + 128) * version + 64;

        if (version >= 2)
        {
            var alignCount = (version / 7) + 2;
            result -= ((25 * alignCount) - 10) * alignCount - 55;

            if (version >= 7)
                result -= 36;   // the two version-information blocks
        }

        return result;
    }

    private static int GetDataCodewords(int version, int ecc) =>
        (GetRawDataModules(version) / 8)
        - (EccCodewordsPerBlock[ecc][version] * EccBlockCount[ecc][version]);

    // ---- error correction ----------------------------------------------------------------------

    /// <summary>
    /// Splits the data into blocks, computes parity for each, and interleaves them - the interleaving
    /// is what makes a burst of damage land across many blocks instead of destroying one.
    /// </summary>
    private static void AddErrorCorrection(ReadOnlySpan<byte> data, int version, int ecc, Span<byte> result)
    {
        var blockCount = EccBlockCount[ecc][version];
        var eccLength = EccCodewordsPerBlock[ecc][version];
        var reedSolomon = ReedSolomon.ForDegree(eccLength);
        Span<byte> parity = stackalloc byte[eccLength];

        // The first blocks are one codeword shorter than the rest.
        var shortLength = data.Length / blockCount;
        var shortCount = blockCount - (data.Length % blockCount);
        var offset = 0;

        for (var block = 0; block < blockCount; block++)
        {
            var isLong = block >= shortCount;
            var codewords = data.Slice(offset, shortLength + (isLong ? 1 : 0));
            offset += codewords.Length;

            // Column by column across the blocks. The last data column holds the long blocks only.
            for (var i = 0; i < shortLength; i++)
                result[(i * blockCount) + block] = codewords[i];
            if (isLong)
                result[(shortLength * blockCount) + block - shortCount] = codewords[shortLength];

            reedSolomon.ComputeParity(codewords, parity);
            for (var i = 0; i < eccLength; i++)
                result[data.Length + (i * blockCount) + block] = parity[i];
        }
    }
}
