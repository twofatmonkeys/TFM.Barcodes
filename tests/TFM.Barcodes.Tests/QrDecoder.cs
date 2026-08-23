using System.Text;

namespace TFM.Barcodes.Tests;

/// <summary>
/// A reference QR reader, used to prove the encoder by round-trip.
/// </summary>
/// <remarks>
/// <para>
/// It works backwards from the finished matrix the way a scanner does: read the format information
/// out of the symbol, undo the mask, walk the data modules in the zigzag, de-interleave the blocks
/// and parse the bit stream back to text. Everything it needs about the symbol - version, error
/// correction level, mask - it reads from the matrix rather than being told, so the format bits and
/// the placement are genuinely under test.
/// </para>
/// <para>
/// It does not error-correct. Damage is not being simulated; the point is that a clean symbol reads
/// back exactly. The parity bytes are verified separately, and more strictly, by
/// <see cref="QrTests.Every_error_correction_block_is_a_valid_Reed_Solomon_codeword"/>.
/// </para>
/// </remarks>
internal static class QrDecoder
{
    private const string AlphanumericCharset = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    private static readonly sbyte[][] EccCodewordsPerBlock =
    [
        [-1, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [-1, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [-1, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];

    private static readonly sbyte[][] EccBlockCount =
    [
        [-1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [-1, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [-1, 1, 1, 2, 4, 4, 4, 5, 5, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    internal sealed record Symbol(int Version, int Ecc, int Mask, string Text, List<byte[]> Blocks, int EccLength);

    public static Symbol Decode(BarcodePattern pattern)
    {
        var size = pattern.ModuleCount;
        if (size != pattern.RowCount)
            throw new FormatException("A QR symbol must be square.");

        if ((size - 17) % 4 != 0)
            throw new FormatException($"A QR symbol of {size} modules is not a valid size.");

        var version = (size - 17) / 4;
        if (version is < 1 or > 40)
            throw new FormatException($"QR version {version} is out of range.");

        var modules = new bool[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
                modules[(y * size) + x] = pattern[x, y];
        }

        var (ecc, mask) = ReadFormat(modules, size);

        var isFunction = MapFunctionModules(size, version);

        // Undo the mask before reading, since XOR is its own inverse.
        ApplyMask(modules, isFunction, size, mask);

        var codewords = ReadCodewords(modules, isFunction, size, version, ecc);
        var blocks = SplitBlocks(codewords, version, ecc);

        var data = blocks.SelectMany(b => b.Take(b.Length - EccCodewordsPerBlock[ecc][version])).ToArray();
        var text = ParseBitStream(data, version);

        return new Symbol(version, ecc, mask, text, blocks, EccCodewordsPerBlock[ecc][version]);
    }

    /// <summary>Reads the format information and verifies its BCH code.</summary>
    private static (int Ecc, int Mask) ReadFormat(bool[] modules, int size)
    {
        var bits = 0;

        // The first copy, wrapped around the top-left finder.
        for (var i = 0; i <= 5; i++)
            bits |= Bit(modules, size, 8, i) << i;

        bits |= Bit(modules, size, 8, 7) << 6;
        bits |= Bit(modules, size, 8, 8) << 7;
        bits |= Bit(modules, size, 7, 8) << 8;

        for (var i = 9; i < 15; i++)
            bits |= Bit(modules, size, 14 - i, 8) << i;

        var unmasked = bits ^ 0x5412;

        // Re-derive the BCH remainder over the five data bits; a mismatch means the format area is
        // wrong, which is the single most damaging thing an encoder can get wrong.
        var data = unmasked >> 10;
        var remainder = data;
        for (var i = 0; i < 10; i++)
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);

        if (((data << 10) | remainder) != unmasked)
            throw new FormatException($"QR format information fails its BCH check (read {unmasked:X4}).");

        // The second copy must agree with the first.
        var second = 0;
        for (var i = 0; i < 8; i++)
            second |= Bit(modules, size, size - 1 - i, 8) << i;
        for (var i = 8; i < 15; i++)
            second |= Bit(modules, size, 8, size - 15 + i) << i;

        if (second != bits)
            throw new FormatException("The two copies of the QR format information disagree.");

        if (!modules[((size - 8) * size) + 8])
            throw new FormatException("The QR dark module is not set.");

        // The stored value is not the enum order; map it back.
        var ecc = (data >> 3) switch
        {
            1 => 0,   // L
            0 => 1,   // M
            3 => 2,   // Q
            _ => 3,   // H
        };

        return (ecc, data & 7);
    }

    private static int Bit(bool[] modules, int size, int x, int y) =>
        modules[(y * size) + x] ? 1 : 0;

    /// <summary>
    /// Rebuilds the map of which modules are function patterns, from the specification's rules
    /// rather than from anything the encoder recorded.
    /// </summary>
    private static bool[] MapFunctionModules(int size, int version)
    {
        var isFunction = new bool[size * size];

        void Reserve(int x, int y)
        {
            if (x >= 0 && x < size && y >= 0 && y < size)
                isFunction[(y * size) + x] = true;
        }

        // Finder patterns with their separators, and the adjacent format-information areas.
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
        {
            for (var dy = -4; dy <= 4; dy++)
            {
                for (var dx = -4; dx <= 4; dx++)
                    Reserve(cx + dx, cy + dy);
            }
        }

        // Timing patterns.
        for (var i = 0; i < size; i++)
        {
            Reserve(6, i);
            Reserve(i, 6);
        }

        // Alignment patterns, minus the three that sit under finders.
        var positions = AlignmentPositions(version, size);
        for (var i = 0; i < positions.Length; i++)
        {
            for (var j = 0; j < positions.Length; j++)
            {
                var skip = (i == 0 && j == 0)
                    || (i == 0 && j == positions.Length - 1)
                    || (i == positions.Length - 1 && j == 0);

                if (skip)
                    continue;

                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                        Reserve(positions[i] + dx, positions[j] + dy);
                }
            }
        }

        // Format information, including the dark module.
        for (var i = 0; i <= 8; i++)
        {
            Reserve(8, i);
            Reserve(i, 8);
        }
        for (var i = 0; i < 8; i++)
        {
            Reserve(size - 1 - i, 8);
            Reserve(8, size - 1 - i);
        }

        // Version information, for versions 7 and above.
        if (version >= 7)
        {
            for (var i = 0; i < 18; i++)
            {
                var a = size - 11 + (i % 3);
                var b = i / 3;
                Reserve(a, b);
                Reserve(b, a);
            }
        }

        return isFunction;
    }

    private static int[] AlignmentPositions(int version, int size)
    {
        if (version == 1)
            return [];

        var count = (version / 7) + 2;
        var step = version == 32 ? 26 : ((version * 4) + (count * 2) + 1) / ((count * 2) - 2) * 2;

        var result = new int[count];
        result[0] = 6;

        var pos = size - 7;
        for (var i = count - 1; i >= 1; i--, pos -= step)
            result[i] = pos;

        return result;
    }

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

    private static byte[] ReadCodewords(bool[] modules, bool[] isFunction, int size, int version, int ecc)
    {
        var total = RawDataModules(version) / 8;
        var result = new byte[total];
        var bit = 0;

        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
                right = 5;

            for (var vertical = 0; vertical < size; vertical++)
            {
                for (var column = 0; column < 2; column++)
                {
                    var x = right - column;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vertical : vertical;

                    if (isFunction[(y * size) + x])
                        continue;

                    if (bit < total * 8)
                    {
                        if (modules[(y * size) + x])
                            result[bit >> 3] |= (byte)(1 << (7 - (bit & 7)));
                        bit++;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Reverses the interleaving back into whole blocks of data followed by parity.</summary>
    private static List<byte[]> SplitBlocks(byte[] codewords, int version, int ecc)
    {
        var blockCount = EccBlockCount[ecc][version];
        var eccLength = EccCodewordsPerBlock[ecc][version];
        var rawCodewords = RawDataModules(version) / 8;
        var dataCodewords = rawCodewords - (eccLength * blockCount);

        var shortBlockLength = dataCodewords / blockCount;
        var shortBlockCount = blockCount - (rawCodewords % blockCount);

        var blocks = new List<byte[]>(blockCount);
        for (var i = 0; i < blockCount; i++)
            blocks.Add(new byte[shortBlockLength + (i < shortBlockCount ? 0 : 1) + eccLength]);

        var index = 0;

        for (var column = 0; column <= shortBlockLength; column++)
        {
            for (var block = 0; block < blockCount; block++)
            {
                if (column == shortBlockLength && block < shortBlockCount)
                    continue;

                blocks[block][column] = codewords[index++];
            }
        }

        for (var column = 0; column < eccLength; column++)
        {
            for (var block = 0; block < blockCount; block++)
            {
                var dataLength = blocks[block].Length - eccLength;
                blocks[block][dataLength + column] = codewords[index++];
            }
        }

        return blocks;
    }

    private static int RawDataModules(int version)
    {
        var result = ((16 * version) + 128) * version + 64;

        if (version >= 2)
        {
            var alignCount = (version / 7) + 2;
            result -= ((25 * alignCount) - 10) * alignCount - 55;

            if (version >= 7)
                result -= 36;
        }

        return result;
    }

    /// <summary>Parses the mode, character count and payload back to text.</summary>
    private static string ParseBitStream(byte[] data, int version)
    {
        var reader = new BitReader(data);
        var mode = reader.Read(4);

        var countBits = mode switch
        {
            1 => version <= 9 ? 10 : version <= 26 ? 12 : 14,
            2 => version <= 9 ? 9 : version <= 26 ? 11 : 13,
            4 => version <= 9 ? 8 : 16,
            _ => throw new FormatException($"QR mode indicator {mode} is not one this library emits."),
        };

        var count = reader.Read(countBits);
        var text = new StringBuilder();

        switch (mode)
        {
            case 1:
                for (var i = 0; i < count;)
                {
                    var run = Math.Min(3, count - i);
                    var chunk = reader.Read((run * 3) + 1);
                    text.Append(chunk.ToString(new string('0', run), System.Globalization.CultureInfo.InvariantCulture));
                    i += run;
                }
                break;

            case 2:
                for (var i = 0; i < count;)
                {
                    if (count - i >= 2)
                    {
                        var pair = reader.Read(11);
                        text.Append(AlphanumericCharset[pair / 45]);
                        text.Append(AlphanumericCharset[pair % 45]);
                        i += 2;
                    }
                    else
                    {
                        text.Append(AlphanumericCharset[reader.Read(6)]);
                        i++;
                    }
                }
                break;

            default:
                var bytes = new byte[count];
                for (var i = 0; i < count; i++)
                    bytes[i] = (byte)reader.Read(8);
                text.Append(Encoding.UTF8.GetString(bytes));
                break;
        }

        return text.ToString();
    }

    private sealed class BitReader(byte[] data)
    {
        private int _position;

        public int Read(int bits)
        {
            var value = 0;
            for (var i = 0; i < bits; i++)
            {
                var byteIndex = _position >> 3;
                if (byteIndex >= data.Length)
                    throw new FormatException("The QR bit stream ended early.");

                var bit = (data[byteIndex] >> (7 - (_position & 7))) & 1;
                value = (value << 1) | bit;
                _position++;
            }
            return value;
        }
    }
}
