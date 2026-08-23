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
/// </remarks>
internal sealed class QrEncoder : ISymbologyEncoder
{
    private const int MinVersion = 1;
    private const int MaxVersion = 40;

    /// <summary>The specification's minimum quiet zone for QR is four modules on every side.</summary>
    private const int QuietZone = 4;

    private const string AlphanumericCharset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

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
        [-1, 1, 1, 2, 4, 4, 4, 5, 5, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    /// <summary>The format-information value for each level. Deliberately not the enum order.</summary>
    private static readonly int[] FormatBits = [1, 0, 3, 2];

    public BarcodePattern Encode(string value, BarcodeOptions options)
    {
        if (string.IsNullOrEmpty(value))
            throw new BarcodeException("QR cannot encode an empty value.");

        var ecc = (int)options.QrErrorCorrection;
        if (ecc is < 0 or > 3)
            throw new BarcodeException($"QR error correction level {options.QrErrorCorrection} is not valid.");

        var mode = ChooseMode(value);
        var version = ChooseVersion(value, mode, ecc, options.QrVersion);

        var bits = BuildBitStream(value, mode, version, ecc);
        var codewords = AddErrorCorrection(bits, version, ecc);

        var size = (version * 4) + 17;
        var modules = new bool[size * size];
        var isFunction = new bool[size * size];

        DrawFunctionPatterns(modules, isFunction, size, version, ecc);
        DrawCodewords(modules, isFunction, size, codewords);

        var mask = ChooseMask(modules, isFunction, size, version, ecc);
        ApplyMask(modules, isFunction, size, mask);
        DrawFormatBits(modules, isFunction, size, ecc, mask);

        // QR carries its own data; a caption would be redundant, so it is off unless asked for.
        var caption = options.IncludeCaption == true ? value : null;

        return new BarcodePattern(BarcodeSymbology.Qr, value, modules, size, size, caption,
            options.QuietZoneModules ?? QuietZone);
    }

    // ---- mode and version ----------------------------------------------------------------------

    private enum QrMode { Numeric, Alphanumeric, Byte }

    private static QrMode ChooseMode(string value)
    {
        var numeric = true;
        var alphanumeric = true;

        foreach (var c in value)
        {
            if (!char.IsAsciiDigit(c))
                numeric = false;
            if (AlphanumericCharset.IndexOf(c) < 0)
                alphanumeric = false;
        }

        if (numeric) return QrMode.Numeric;
        if (alphanumeric) return QrMode.Alphanumeric;
        return QrMode.Byte;
    }

    private static int ChooseVersion(string value, QrMode mode, int ecc, int? requested)
    {
        if (requested.HasValue)
        {
            var v = requested.Value;
            if (v is < MinVersion or > MaxVersion)
                throw new BarcodeException($"QR version must be between {MinVersion} and {MaxVersion}, but got {v}.");

            if (BitLength(value, mode, v) > GetDataCodewords(v, ecc) * 8)
                throw new BarcodeException(
                    $"QR version {v} at level {(QrErrorCorrection)ecc} cannot hold {value.Length} characters.");

            return v;
        }

        for (var v = MinVersion; v <= MaxVersion; v++)
        {
            if (BitLength(value, mode, v) <= GetDataCodewords(v, ecc) * 8)
                return v;
        }

        throw new BarcodeException(
            $"QR cannot hold {value.Length} characters at level {(QrErrorCorrection)ecc}: the largest version (40) is too small.");
    }

    /// <summary>Bits needed for mode indicator, character count and payload at this version.</summary>
    private static int BitLength(string value, QrMode mode, int version)
    {
        var count = mode == QrMode.Byte ? Encoding.UTF8.GetByteCount(value) : value.Length;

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

    private static byte[] BuildBitStream(string value, QrMode mode, int version, int ecc)
    {
        var bits = new BitBuffer();

        var indicator = mode switch
        {
            QrMode.Numeric => 1,
            QrMode.Alphanumeric => 2,
            _ => 4,
        };
        bits.Append(indicator, 4);

        switch (mode)
        {
            case QrMode.Numeric:
                bits.Append(value.Length, CharCountBits(mode, version));
                for (var i = 0; i < value.Length;)
                {
                    var run = Math.Min(3, value.Length - i);
                    var chunk = int.Parse(value.Substring(i, run), System.Globalization.CultureInfo.InvariantCulture);
                    bits.Append(chunk, (run * 3) + 1);
                    i += run;
                }
                break;

            case QrMode.Alphanumeric:
                bits.Append(value.Length, CharCountBits(mode, version));
                for (var i = 0; i < value.Length;)
                {
                    if (i + 1 < value.Length)
                    {
                        var pair = (AlphanumericCharset.IndexOf(value[i]) * 45)
                                   + AlphanumericCharset.IndexOf(value[i + 1]);
                        bits.Append(pair, 11);
                        i += 2;
                    }
                    else
                    {
                        bits.Append(AlphanumericCharset.IndexOf(value[i]), 6);
                        i++;
                    }
                }
                break;

            default:
                var bytes = Encoding.UTF8.GetBytes(value);
                bits.Append(bytes.Length, CharCountBits(mode, version));
                foreach (var b in bytes)
                    bits.Append(b, 8);
                break;
        }

        var capacity = GetDataCodewords(version, ecc) * 8;

        // Terminator: up to four zero bits, or fewer if the stream is nearly full.
        bits.Append(0, Math.Min(4, capacity - bits.Length));

        // Pad to a whole byte, then alternate the two specified pad codewords to fill the capacity.
        bits.Append(0, (8 - (bits.Length % 8)) % 8);

        var pad = 0xEC;
        while (bits.Length < capacity)
        {
            bits.Append(pad, 8);
            pad = pad == 0xEC ? 0x11 : 0xEC;
        }

        return bits.ToBytes();
    }

    /// <summary>Accumulates a big-endian bit stream.</summary>
    private sealed class BitBuffer
    {
        private readonly List<byte> _bytes = new();
        private int _bitCount;

        public int Length => _bitCount;

        public void Append(int value, int bits)
        {
            for (var i = bits - 1; i >= 0; i--)
            {
                if (_bitCount % 8 == 0)
                    _bytes.Add(0);

                if (((value >> i) & 1) != 0)
                    _bytes[^1] |= (byte)(1 << (7 - (_bitCount % 8)));

                _bitCount++;
            }
        }

        public byte[] ToBytes() => _bytes.ToArray();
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

    // ---- Reed-Solomon --------------------------------------------------------------------------

    /// <summary>
    /// Splits the data into blocks, appends parity to each, and interleaves them - the interleaving
    /// is what makes a burst of damage land across many blocks instead of destroying one.
    /// </summary>
    private static byte[] AddErrorCorrection(byte[] data, int version, int ecc)
    {
        var blockCount = EccBlockCount[ecc][version];
        var eccLength = EccCodewordsPerBlock[ecc][version];
        var rawCodewords = GetRawDataModules(version) / 8;
        var dataCodewords = rawCodewords - (eccLength * blockCount);

        var shortBlockLength = dataCodewords / blockCount;
        var shortBlockCount = blockCount - (rawCodewords % blockCount);

        var generator = BuildGenerator(eccLength);
        var blocks = new byte[blockCount][];

        var offset = 0;
        for (var i = 0; i < blockCount; i++)
        {
            var length = shortBlockLength + (i < shortBlockCount ? 0 : 1);
            var block = new byte[length + eccLength];
            Array.Copy(data, offset, block, 0, length);
            offset += length;

            var parity = ComputeParity(block.AsSpan(0, length), generator);
            parity.CopyTo(block.AsSpan(length));

            blocks[i] = block;
        }

        // Interleave: column by column across the blocks. The short blocks have no data codeword at
        // the last data column, hence the skip.
        var result = new byte[rawCodewords];
        var index = 0;

        for (var column = 0; column <= shortBlockLength; column++)
        {
            for (var block = 0; block < blockCount; block++)
            {
                if (column == shortBlockLength && block < shortBlockCount)
                    continue;

                result[index++] = blocks[block][column];
            }
        }

        for (var column = 0; column < eccLength; column++)
        {
            for (var block = 0; block < blockCount; block++)
            {
                var dataLength = blocks[block].Length - eccLength;
                result[index++] = blocks[block][dataLength + column];
            }
        }

        return result;
    }

    /// <summary>The divisor polynomial for a given number of parity codewords.</summary>
    private static byte[] BuildGenerator(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;

        // Multiply by (x - a^i) for each i, where a is 0x02, the generator of GF(256).
        var root = (byte)1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree)
                    result[j] ^= result[j + 1];
            }
            root = Multiply(root, 0x02);
        }

        return result;
    }

    private static byte[] ComputeParity(ReadOnlySpan<byte> data, byte[] generator)
    {
        var result = new byte[generator.Length];

        foreach (var b in data)
        {
            var factor = (byte)(b ^ result[0]);
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;

            for (var i = 0; i < result.Length; i++)
                result[i] ^= Multiply(generator[i], factor);
        }

        return result;
    }

    /// <summary>Multiplication in GF(256) modulo the QR primitive polynomial x^8 + x^4 + x^3 + x^2 + 1.</summary>
    private static byte Multiply(byte x, byte y)
    {
        var result = 0;
        for (var i = 7; i >= 0; i--)
        {
            result = (result << 1) ^ ((result >> 7) * 0x11D);
            result ^= ((y >> i) & 1) * x;
        }
        return (byte)result;
    }

    // ---- the matrix ----------------------------------------------------------------------------

    private static void DrawFunctionPatterns(bool[] modules, bool[] isFunction, int size, int version, int ecc)
    {
        // Timing patterns: alternating modules along row 6 and column 6.
        for (var i = 0; i < size; i++)
        {
            SetFunction(modules, isFunction, size, 6, i, i % 2 == 0);
            SetFunction(modules, isFunction, size, i, 6, i % 2 == 0);
        }

        // Finder patterns, with their separators, in three corners.
        DrawFinder(modules, isFunction, size, 3, 3);
        DrawFinder(modules, isFunction, size, size - 4, 3);
        DrawFinder(modules, isFunction, size, 3, size - 4);

        // Alignment patterns at every intersection, minus the three that collide with finders.
        var positions = GetAlignmentPositions(version, size);
        for (var i = 0; i < positions.Length; i++)
        {
            for (var j = 0; j < positions.Length; j++)
            {
                var skip = (i == 0 && j == 0)
                    || (i == 0 && j == positions.Length - 1)
                    || (i == positions.Length - 1 && j == 0);

                if (!skip)
                    DrawAlignment(modules, isFunction, size, positions[i], positions[j]);
            }
        }

        // Format and version information: reserved here, with the real bits written after masking.
        DrawFormatBits(modules, isFunction, size, ecc, 0);
        DrawVersionBits(modules, isFunction, size, version);
    }

    private static void DrawFinder(bool[] modules, bool[] isFunction, int size, int cx, int cy)
    {
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var x = cx + dx;
                var y = cy + dy;
                if (x < 0 || x >= size || y < 0 || y >= size)
                    continue;

                // Concentric rings: dark at Chebyshev distance 0-1 and 3, light at 2 and 4.
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunction(modules, isFunction, size, x, y, distance != 2 && distance != 4);
            }
        }
    }

    private static void DrawAlignment(bool[] modules, bool[] isFunction, int size, int cx, int cy)
    {
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunction(modules, isFunction, size, cx + dx, cy + dy, distance != 1);
            }
        }
    }

    private static int[] GetAlignmentPositions(int version, int size)
    {
        if (version == 1)
            return [];

        var count = (version / 7) + 2;

        // Version 32 is the one case the general formula does not produce; the specification fixes
        // its step at 26.
        var step = version == 32
            ? 26
            : ((version * 4) + (count * 2) + 1) / ((count * 2) - 2) * 2;

        var result = new int[count];
        result[0] = 6;

        var pos = size - 7;
        for (var i = count - 1; i >= 1; i--, pos -= step)
            result[i] = pos;

        return result;
    }

    private static void DrawFormatBits(bool[] modules, bool[] isFunction, int size, int ecc, int mask)
    {
        var data = (FormatBits[ecc] << 3) | mask;

        // BCH(15, 5), then XOR with the specified mask so an all-zero format is never valid.
        var remainder = data;
        for (var i = 0; i < 10; i++)
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);

        var bits = ((data << 10) | remainder) ^ 0x5412;

        // First copy, wrapped around the top-left finder.
        for (var i = 0; i <= 5; i++)
            SetFunction(modules, isFunction, size, 8, i, GetBit(bits, i));

        SetFunction(modules, isFunction, size, 8, 7, GetBit(bits, 6));
        SetFunction(modules, isFunction, size, 8, 8, GetBit(bits, 7));
        SetFunction(modules, isFunction, size, 7, 8, GetBit(bits, 8));

        for (var i = 9; i < 15; i++)
            SetFunction(modules, isFunction, size, 14 - i, 8, GetBit(bits, i));

        // Second copy, split between the other two finders.
        for (var i = 0; i < 8; i++)
            SetFunction(modules, isFunction, size, size - 1 - i, 8, GetBit(bits, i));

        for (var i = 8; i < 15; i++)
            SetFunction(modules, isFunction, size, 8, size - 15 + i, GetBit(bits, i));

        // The dark module, always set, always here.
        SetFunction(modules, isFunction, size, 8, size - 8, true);
    }

    private static void DrawVersionBits(bool[] modules, bool[] isFunction, int size, int version)
    {
        if (version < 7)
            return;

        // BCH(18, 6). No XOR mask on this one.
        var remainder = version;
        for (var i = 0; i < 12; i++)
            remainder = (remainder << 1) ^ ((remainder >> 11) * 0x1F25);

        var bits = (version << 12) | remainder;

        for (var i = 0; i < 18; i++)
        {
            var bit = GetBit(bits, i);
            var a = size - 11 + (i % 3);
            var b = i / 3;

            SetFunction(modules, isFunction, size, a, b, bit);
            SetFunction(modules, isFunction, size, b, a, bit);
        }
    }

    /// <summary>
    /// Snakes the codewords through every non-function module: two columns at a time, right to
    /// left, alternating upward and downward, skipping the vertical timing column.
    /// </summary>
    private static void DrawCodewords(bool[] modules, bool[] isFunction, int size, byte[] codewords)
    {
        var bit = 0;

        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
                right = 5;   // column 6 is the timing pattern, so the pair shifts left by one

            for (var vertical = 0; vertical < size; vertical++)
            {
                for (var column = 0; column < 2; column++)
                {
                    var x = right - column;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vertical : vertical;

                    if (isFunction[(y * size) + x])
                        continue;

                    if (bit < codewords.Length * 8)
                    {
                        modules[(y * size) + x] = GetBit(codewords[bit >> 3], 7 - (bit & 7));
                        bit++;
                    }
                    // Anything past the data is a remainder module and stays light.
                }
            }
        }
    }

    // ---- masking -------------------------------------------------------------------------------

    private static int ChooseMask(bool[] modules, bool[] isFunction, int size, int version, int ecc)
    {
        var best = 0;
        var bestPenalty = int.MaxValue;

        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, isFunction, size, mask);
            DrawFormatBits(modules, isFunction, size, ecc, mask);

            var penalty = Penalty(modules, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = mask;
            }

            ApplyMask(modules, isFunction, size, mask);   // XOR is its own inverse
        }

        return best;
    }

    /// <summary>XORs the mask over every data module. Applying it twice undoes it.</summary>
    private static void ApplyMask(bool[] modules, bool[] isFunction, int size, int mask)
    {
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (isFunction[(y * size) + x])
                    continue;

                var invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((y / 2) + (x / 3)) % 2 == 0,
                    5 => (x * y % 2) + (x * y % 3) == 0,
                    6 => ((x * y % 2) + (x * y % 3)) % 2 == 0,
                    _ => ((x * y % 3) + ((x + y) % 2)) % 2 == 0,
                };

                if (invert)
                    modules[(y * size) + x] = !modules[(y * size) + x];
            }
        }
    }

    /// <summary>
    /// The four penalty rules. Lower is better: they push the chooser away from patterns a scanner
    /// finds hard - long same-colour runs, solid blocks, anything resembling a finder, and a badly
    /// skewed dark/light balance.
    /// </summary>
    private static int Penalty(bool[] modules, int size)
    {
        const int N1 = 3, N2 = 3, N3 = 40, N4 = 10;
        var penalty = 0;

        // Rule 1: runs of five or more identical modules in a row or column.
        for (var y = 0; y < size; y++)
        {
            penalty += LinePenalty(modules, size, y, horizontal: true, N1);
            penalty += LinePenalty(modules, size, y, horizontal: false, N1);
        }

        // Rule 2: every 2x2 block of one colour.
        for (var y = 0; y < size - 1; y++)
        {
            for (var x = 0; x < size - 1; x++)
            {
                var m = modules[(y * size) + x];
                if (m == modules[(y * size) + x + 1]
                    && m == modules[((y + 1) * size) + x]
                    && m == modules[((y + 1) * size) + x + 1])
                {
                    penalty += N2;
                }
            }
        }

        // Rule 3: the 1:1:3:1:1 finder-like sequence with four light modules on either side.
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (x + 10 < size && MatchesFinderRun(modules, size, x, y, horizontal: true))
                    penalty += N3;
                if (y + 10 < size && MatchesFinderRun(modules, size, x, y, horizontal: false))
                    penalty += N3;
            }
        }

        // Rule 4: how far the proportion of dark modules strays from half, in 5% steps.
        var dark = 0;
        foreach (var m in modules)
        {
            if (m) dark++;
        }

        var total = size * size;
        var deviation = Math.Abs((dark * 20) - (total * 10)) / total;
        penalty += deviation * N4;

        return penalty;
    }

    private static int LinePenalty(bool[] modules, int size, int line, bool horizontal, int n1)
    {
        var penalty = 0;
        var runColour = false;
        var runLength = 0;

        for (var i = 0; i < size; i++)
        {
            var m = horizontal ? modules[(line * size) + i] : modules[(i * size) + line];

            if (i > 0 && m == runColour)
            {
                runLength++;
                if (runLength == 5)
                    penalty += n1;
                else if (runLength > 5)
                    penalty++;
            }
            else
            {
                runColour = m;
                runLength = 1;
            }
        }

        return penalty;
    }

    /// <summary>The 1:1:3:1:1 ratio plus four light modules, in either orientation.</summary>
    private static bool MatchesFinderRun(bool[] modules, int size, int x, int y, bool horizontal)
    {
        // dark light dark dark dark light dark, then four light.
        ReadOnlySpan<bool> wanted =
            [true, false, true, true, true, false, true, false, false, false, false];

        for (var i = 0; i < 11; i++)
        {
            var m = horizontal
                ? modules[(y * size) + x + i]
                : modules[((y + i) * size) + x];

            if (m != wanted[i])
                return false;
        }

        return true;
    }

    // ---- helpers -------------------------------------------------------------------------------

    private static void SetFunction(bool[] modules, bool[] isFunction, int size, int x, int y, bool dark)
    {
        if (x < 0 || x >= size || y < 0 || y >= size)
            return;

        modules[(y * size) + x] = dark;
        isFunction[(y * size) + x] = true;
    }

    private static bool GetBit(int value, int index) => ((value >> index) & 1) != 0;
}
