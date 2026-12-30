using System.Numerics;

namespace TFM.Barcodes;

/// <summary>
/// Operations on one row of modules packed 64 to a word, module 0 in the lowest bit. Encoders build
/// these and renderers scan them a word at a time, which is most of what makes both quick.
/// </summary>
internal static class ModuleBits
{
    public static int WordsFor(int modules) => (modules + 63) >> 6;

    public static bool Get(ReadOnlySpan<ulong> row, int index) => ((row[index >> 6] >> (index & 63)) & 1) != 0;

    /// <summary>
    /// Finds the next run of dark modules at or after <paramref name="start"/>. Bits past the end of
    /// the row must be clear, which every encoder guarantees.
    /// </summary>
    public static bool NextRun(ReadOnlySpan<ulong> row, int start, out int first, out int length)
    {
        first = Next(row, start, invert: 0);
        length = first < 0 ? 0 : Next(row, first, invert: ulong.MaxValue) - first;

        // A run reaching the very last bit of the last word has no light module after it.
        if (first >= 0 && length < 0)
            length = (row.Length * 64) - first;

        return first >= 0;
    }

    /// <summary>Index of the next set bit (or clear bit, when inverted), or -1 when there is none.</summary>
    private static int Next(ReadOnlySpan<ulong> row, int start, ulong invert)
    {
        var word = start >> 6;
        if (word >= row.Length)
            return -1;

        var bits = (row[word] ^ invert) & (ulong.MaxValue << (start & 63));
        while (bits == 0)
        {
            if (++word >= row.Length)
                return -1;
            bits = row[word] ^ invert;
        }

        return (word << 6) + BitOperations.TrailingZeroCount(bits);
    }
}
