using System.Buffers;
using System.Numerics;

namespace TFM.Barcodes.Symbologies;

/// <summary>
/// The parts of a QR symbol that depend only on its version - function patterns, and where each data
/// bit goes - plus the masking and penalty rules, which work on them.
/// </summary>
/// <remarks>
/// The symbol is held as packed rows and again as packed columns, because half the penalty rules read
/// down the columns. That lets every rule test 64 modules at once. A template is built the first time
/// its version is used and kept; the largest takes about 65 KB, a typical one under 5 KB.
/// </remarks>
internal sealed class QrTemplate
{
    private static readonly QrTemplate?[] Cache = new QrTemplate?[41];

    private readonly int _version;
    private readonly int _words;

    // Rows first, then columns, each line _words long.
    private readonly ulong[] _function;    // dark modules of the function patterns, format bits excluded
    private readonly ulong[] _dataArea;    // modules that carry data, and so are masked

    /// <summary>Module of each data bit in the order the codewords fill them, as (x &lt;&lt; 8) | y.</summary>
    private readonly ushort[] _placement;

    private QrTemplate(int version)
    {
        _version = version;
        Size = SizeOf(version);
        _words = ModuleBits.WordsFor(Size);
        _function = new ulong[Size * _words * 2];

        // Every module starts as data; the function patterns then claim theirs.
        _dataArea = new ulong[Size * _words * 2];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
                Set(_dataArea, x, y);
        }

        DrawFunctionPatterns();
        _placement = MapPlacement();
    }

    public int Size { get; }

    public static int SizeOf(int version) => (version * 4) + 17;

    /// <summary>The template for a version. Two threads may both build one; either will do.</summary>
    public static QrTemplate ForVersion(int version)
    {
        // Volatile, so that another thread that sees the reference also sees the finished tables.
        if (Volatile.Read(ref Cache[version]) is { } cached)
            return cached;

        var built = new QrTemplate(version);
        Volatile.Write(ref Cache[version], built);
        return built;
    }

    // ---- drawing a symbol ----------------------------------------------------------------------

    /// <summary>
    /// The most words of working space to take from the stack: 3 KB, enough for versions 1 to 11. The
    /// largest version needs 25 KB, too much for a thread with a small stack.
    /// </summary>
    private const int MaxStackWords = 384;

    /// <summary>Places the codewords, applies the best mask and returns the finished rows.</summary>
    public ulong[] Draw(ReadOnlySpan<byte> codewords, int ecc)
    {
        // Three copies of the symbol: before masking, the mask being tried, and the best so far.
        var words = _function.Length * 3;
        if (words <= MaxStackWords)
            return Draw(codewords, ecc, stackalloc ulong[words]);

        var rented = ArrayPool<ulong>.Shared.Rent(words);
        try
        {
            return Draw(codewords, ecc, rented.AsSpan(0, words));
        }
        finally
        {
            ArrayPool<ulong>.Shared.Return(rented);
        }
    }

    /// <summary>The working space may hold anything to begin with: each part is overwritten first.</summary>
    private ulong[] Draw(ReadOnlySpan<byte> codewords, int ecc, Span<ulong> space)
    {
        var length = _function.Length;
        var unmasked = space[..length];
        _function.CopyTo(unmasked);
        PlaceCodewords(codewords, unmasked);

        var candidate = space.Slice(length, length);
        var best = space[(length * 2)..];
        var bestPenalty = int.MaxValue;

        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(unmasked, mask, candidate);
            DrawFormatBits(candidate, ecc, mask);

            var penalty = Penalty(candidate, bestPenalty);
            if (penalty >= bestPenalty)
                continue;

            bestPenalty = penalty;
            var previous = best;
            best = candidate;
            candidate = previous;
        }

        return best[..(length / 2)].ToArray();
    }

    /// <summary>Marks a module dark in both the rows and the columns.</summary>
    private void Set(Span<ulong> lines, int x, int y)
    {
        lines[(y * _words) + (x >> 6)] |= 1UL << (x & 63);
        lines[((Size + x) * _words) + (y >> 6)] |= 1UL << (y & 63);
    }

    /// <summary>Draws one function module, and takes it out of the data area.</summary>
    private void SetFunction(int x, int y, bool dark)
    {
        if (x < 0 || x >= Size || y < 0 || y >= Size)
            return;

        _dataArea[(y * _words) + (x >> 6)] &= ~(1UL << (x & 63));
        _dataArea[((Size + x) * _words) + (y >> 6)] &= ~(1UL << (y & 63));

        // Alignment patterns are drawn over the timing lines, so a light module must clear a dark one.
        _function[(y * _words) + (x >> 6)] &= ~(1UL << (x & 63));
        _function[((Size + x) * _words) + (y >> 6)] &= ~(1UL << (y & 63));
        if (dark)
            Set(_function, x, y);
    }

    private void DrawFunctionPatterns()
    {
        // Timing patterns: alternating modules along row 6 and column 6.
        for (var i = 0; i < Size; i++)
        {
            SetFunction(6, i, i % 2 == 0);
            SetFunction(i, 6, i % 2 == 0);
        }

        // Finder patterns, with their separators, in three corners.
        DrawRings(3, 3, 4);
        DrawRings(Size - 4, 3, 4);
        DrawRings(3, Size - 4, 4);

        // Alignment patterns at every intersection, minus the three that collide with finders.
        var positions = GetAlignmentPositions();
        for (var i = 0; i < positions.Length; i++)
        {
            for (var j = 0; j < positions.Length; j++)
            {
                var skip = (i == 0 && j == 0)
                    || (i == 0 && j == positions.Length - 1)
                    || (i == positions.Length - 1 && j == 0);

                if (!skip)
                    DrawRings(positions[i], positions[j], 2);
            }
        }

        // Format modules are reserved here, light, and written once the mask is known. The dark
        // module beside them never changes.
        for (var i = 0; i < 9; i++)
        {
            if (i != 6)
            {
                SetFunction(8, i, false);
                SetFunction(i, 8, false);
            }
        }
        for (var i = 0; i < 8; i++)
        {
            SetFunction(Size - 1 - i, 8, false);
            SetFunction(8, Size - 1 - i, i == 7);
        }

        DrawVersionBits();
    }

    /// <summary>
    /// Concentric square rings about a centre. A finder with its separator reaches 4 modules out: dark
    /// at distance 0, 1 and 3, light at 2 and 4. An alignment pattern reaches 2: dark at 0 and 2.
    /// </summary>
    private void DrawRings(int cx, int cy, int reach)
    {
        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunction(cx + dx, cy + dy, reach == 4 ? distance is 0 or 1 or 3 : distance != 1);
            }
        }
    }

    private int[] GetAlignmentPositions()
    {
        if (_version == 1)
            return [];

        var count = (_version / 7) + 2;

        // Version 32 is the one case the general formula does not produce; the specification fixes
        // its step at 26.
        var step = _version == 32
            ? 26
            : ((_version * 4) + (count * 2) + 1) / ((count * 2) - 2) * 2;

        var result = new int[count];
        result[0] = 6;

        var pos = Size - 7;
        for (var i = count - 1; i >= 1; i--, pos -= step)
            result[i] = pos;

        return result;
    }

    private void DrawVersionBits()
    {
        if (_version < 7)
            return;

        // BCH(18, 6). No XOR mask on this one.
        var remainder = _version;
        for (var i = 0; i < 12; i++)
            remainder = (remainder << 1) ^ ((remainder >> 11) * 0x1F25);

        var bits = (_version << 12) | remainder;

        for (var i = 0; i < 18; i++)
        {
            var dark = ((bits >> i) & 1) != 0;
            var a = Size - 11 + (i % 3);
            var b = i / 3;

            SetFunction(a, b, dark);
            SetFunction(b, a, dark);
        }
    }

    /// <summary>Writes both copies of the format information onto a masked symbol.</summary>
    private void DrawFormatBits(Span<ulong> lines, int ecc, int mask)
    {
        // The format value for each level. Deliberately not the enum order.
        ReadOnlySpan<byte> levels = [1, 0, 3, 2];
        var data = (levels[ecc] << 3) | mask;

        // BCH(15, 5), then XOR with the specified mask so an all-zero format is never valid.
        var remainder = data;
        for (var i = 0; i < 10; i++)
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);

        var bits = ((data << 10) | remainder) ^ 0x5412;

        for (var i = 0; i < 15; i++)
        {
            if (((bits >> i) & 1) == 0)
                continue;

            // First copy, wrapped around the top-left finder and stepping over the timing lines.
            if (i < 8)
                Set(lines, 8, i < 6 ? i : i + 1);
            else
                Set(lines, i == 8 ? 7 : 14 - i, 8);

            // Second copy, split between the other two finders.
            if (i < 8)
                Set(lines, Size - 1 - i, 8);
            else
                Set(lines, 8, Size - 15 + i);
        }
    }

    // ---- data ----------------------------------------------------------------------------------

    /// <summary>
    /// Snakes through every data module: two columns at a time, right to left, alternating upward and
    /// downward, skipping the vertical timing column.
    /// </summary>
    private ushort[] MapPlacement()
    {
        var result = new List<ushort>(Size * Size);

        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
                right = 5;   // column 6 is the timing pattern, so the pair shifts left by one

            var upward = ((right + 1) & 2) == 0;
            for (var vertical = 0; vertical < Size; vertical++)
            {
                var y = upward ? Size - 1 - vertical : vertical;
                for (var x = right; x >= right - 1; x--)
                {
                    if (ModuleBits.Get(_dataArea.AsSpan(y * _words, _words), x))
                        result.Add((ushort)((x << 8) | y));
                }
            }
        }

        // The last few modules can be a remainder that no codeword reaches. They stay light.
        return [.. result];
    }

    private void PlaceCodewords(ReadOnlySpan<byte> codewords, Span<ulong> lines)
    {
        var columns = Size * _words;

        for (var i = 0; i < codewords.Length; i++)
        {
            var targets = _placement.AsSpan(i * 8, 8);

            // Visit only the set bits, most significant first.
            for (uint bits = codewords[i]; bits != 0; bits &= bits - 1)
            {
                var target = targets[7 - BitOperations.TrailingZeroCount(bits)];
                var x = target >> 8;
                var y = target & 0xFF;
                lines[(y * _words) + (x >> 6)] |= 1UL << (x & 63);
                lines[columns + (x * _words) + (y >> 6)] |= 1UL << (y & 63);
            }
        }
    }

    // ---- masking -------------------------------------------------------------------------------

    /// <summary>
    /// The eight masks repeat every 12 modules in both directions, so 12 lines of each are enough for
    /// any size. Indexed [mask][columns ? 1 : 0], then by line and word.
    /// </summary>
    private static readonly ulong[][][] MaskLines =
    [
        .. Enumerable.Range(0, 8).Select(mask => new[] { BuildMask(mask, columns: false), BuildMask(mask, columns: true) }),
    ];

    private static ulong[] BuildMask(int mask, bool columns)
    {
        var lines = new ulong[12 * 3];
        for (var line = 0; line < 12; line++)
        {
            for (var i = 0; i < 3 * 64; i++)
            {
                if (columns ? Inverts(mask, line, i) : Inverts(mask, i, line))
                    lines[(line * 3) + (i >> 6)] |= 1UL << (i & 63);
            }
        }
        return lines;
    }

    private static bool Inverts(int mask, int x, int y) => mask switch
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

    private void ApplyMask(ReadOnlySpan<ulong> source, int mask, Span<ulong> destination)
    {
        for (var direction = 0; direction < 2; direction++)
        {
            var pattern = MaskLines[mask][direction];
            var offset = direction * Size * _words;

            for (var line = 0; line < Size; line++)
            {
                var repeat = line % 12 * 3;
                for (var word = 0; word < _words; word++)
                {
                    var i = offset + (line * _words) + word;
                    destination[i] = source[i] ^ (pattern[repeat + word] & _dataArea[i]);
                }
            }
        }
    }

    // ---- penalty -------------------------------------------------------------------------------

    /// <summary>
    /// ISO/IEC 18004's four penalty rules. Lower is better: they steer the choice away from patterns a
    /// scanner finds hard. Gives up, returning some value at or above the limit, once the score can
    /// no longer beat it.
    /// </summary>
    private int Penalty(ReadOnlySpan<ulong> lines, int limit)
    {
        var rows = lines[..(lines.Length / 2)];

        // Rule 4: how far the proportion of dark modules strays from half, in 5% steps.
        var dark = 0;
        foreach (var word in rows)
            dark += BitOperations.PopCount(word);

        var total = Size * Size;
        var penalty = Math.Abs((dark * 20) - (total * 10)) / total * 10;

        // Rules 1 and 3 for rows and columns alike, a few lines at a time so a poor mask is
        // abandoned early.
        for (var line = 0; line < Size * 2; line++)
        {
            if ((line & 7) == 0 && penalty >= limit)
                return penalty;
            penalty += LinePenalty(lines.Slice(line * _words, _words));
        }

        // Rule 2: every 2x2 block of one colour.
        for (var y = 0; y < Size - 1; y++)
            penalty += BlockPenalty(rows.Slice(y * _words, _words), rows.Slice((y + 1) * _words, _words));

        return penalty;
    }

    private int LinePenalty(ReadOnlySpan<ulong> line)
    {
        // Positions where a window of five modules still fits inside the symbol.
        var windows = Size - 4;
        var penalty = 0;
        ulong sameBefore = 0;

        // For rule 3, modules outside the symbol count as dark, so its light area must be inside.
        var before = ulong.MaxValue;

        for (var word = 0; word < line.Length; word++)
        {
            var bits = line[word];
            var after = word + 1 < line.Length ? line[word + 1] : 0;

            // Bit x of each of these is the module some way to the right of x.
            var r1 = (bits >> 1) | (after << 63);
            var r2 = (bits >> 2) | (after << 62);
            var r3 = (bits >> 3) | (after << 61);
            var r4 = (bits >> 4) | (after << 60);

            // Rule 1: a run of n modules, five or more, scores n - 2. Such a run holds n - 4 windows
            // of five, so it is one for each window and two more for the run.
            var same = (bits & r1 & r2 & r3 & r4) | ~(bits | r1 | r2 | r3 | r4);
            same &= LowBits(windows - (word * 64));
            var runStarts = same & ~((same << 1) | (sameBefore >> 63));
            penalty += BitOperations.PopCount(same) + (2 * BitOperations.PopCount(runStarts));
            sameBefore = same;

            // Rule 3: dark-light-dark-dark-dark-light-dark, the ratio of a finder, with four light
            // modules before it or after it. The standard does not say whether the quiet zone counts
            // as light; ZXing says not, and agreeing with it lets the tests compare whole symbols.
            var r5 = (bits >> 5) | (after << 59);
            var r6 = (bits >> 6) | (after << 58);
            var finder = bits & ~r1 & r2 & r3 & r4 & ~r5 & r6;
            if (finder != 0)
            {
                var darkAfter = (bits >> 7) | (after << 57) | (bits >> 8) | (after << 56)
                    | (bits >> 9) | (after << 55) | (bits >> 10) | (after << 54)
                    | ~LowBits(Size - 10 - (word * 64));
                var darkBefore = (bits << 1) | (before >> 63) | (bits << 2) | (before >> 62)
                    | (bits << 3) | (before >> 61) | (bits << 4) | (before >> 60);
                penalty += 40 * BitOperations.PopCount(finder & ~(darkAfter & darkBefore));
            }

            before = bits;
        }

        return penalty;
    }

    private int BlockPenalty(ReadOnlySpan<ulong> upper, ReadOnlySpan<ulong> lower)
    {
        var blocks = 0;
        for (var word = 0; word < upper.Length; word++)
        {
            var a = upper[word];
            var b = lower[word];
            var last = word + 1 == upper.Length;
            var aRight = (a >> 1) | (last ? 0 : upper[word + 1] << 63);
            var bRight = (b >> 1) | (last ? 0 : lower[word + 1] << 63);

            var same = (a & b & aRight & bRight) | ~(a | b | aRight | bRight);
            blocks += BitOperations.PopCount(same & LowBits(Size - 1 - (word * 64)));
        }
        return blocks * 3;
    }

    private static ulong LowBits(int count) =>
        count >= 64 ? ulong.MaxValue : count <= 0 ? 0 : (1UL << count) - 1;
}
