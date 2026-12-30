using System.Buffers.Binary;

namespace TFM.Barcodes.Symbologies;

/// <summary>Reed-Solomon parity over GF(256), as QR uses it.</summary>
/// <remarks>
/// Computing parity is polynomial division: each data byte subtracts some multiple of the generator
/// from the remainder. There are only 256 possible multiples, so each generator keeps all of them,
/// and dividing by one byte becomes a shift and an exclusive-or of at most four words.
/// </remarks>
internal sealed class ReedSolomon
{
    /// <summary>QR never uses more than 30 parity bytes a block, so 32 always hold a remainder.</summary>
    private const int Words = 4;

    // One entry per parity length, 8 KB each. QR uses 13 lengths across all versions and levels.
    private static readonly ReedSolomon?[] Cache = new ReedSolomon?[31];

    private readonly int _degree;
    private readonly ulong[] _multiples = new ulong[256 * Words];

    private ReedSolomon(int degree)
    {
        _degree = degree;
        var generator = BuildGenerator(degree);

        Span<byte> multiple = stackalloc byte[Words * 8];
        for (var factor = 0; factor < 256; factor++)
        {
            multiple.Clear();
            for (var i = 0; i < degree; i++)
                multiple[i] = Multiply(generator[i], (byte)factor);

            for (var word = 0; word < Words; word++)
                _multiples[(factor * Words) + word] = BinaryPrimitives.ReadUInt64LittleEndian(multiple[(word * 8)..]);
        }
    }

    /// <summary>The instance for a parity length. Two threads may both build one; either will do.</summary>
    public static ReedSolomon ForDegree(int degree)
    {
        // Volatile, so that another thread that sees the reference also sees the finished tables.
        if (Volatile.Read(ref Cache[degree]) is { } cached)
            return cached;

        var built = new ReedSolomon(degree);
        Volatile.Write(ref Cache[degree], built);
        return built;
    }

    /// <summary>Writes the parity bytes for one block.</summary>
    public void ComputeParity(ReadOnlySpan<byte> data, Span<byte> parity)
    {
        // The remainder as a 32-byte little-endian integer, so moving it along one byte is a shift.
        ulong r0 = 0, r1 = 0, r2 = 0, r3 = 0;

        foreach (var b in data)
        {
            var multiple = _multiples.AsSpan((b ^ (byte)r0) * Words, Words);
            r0 = ((r0 >> 8) | (r1 << 56)) ^ multiple[0];
            r1 = ((r1 >> 8) | (r2 << 56)) ^ multiple[1];
            r2 = ((r2 >> 8) | (r3 << 56)) ^ multiple[2];
            r3 = (r3 >> 8) ^ multiple[3];
        }

        Span<byte> remainder = stackalloc byte[Words * 8];
        BinaryPrimitives.WriteUInt64LittleEndian(remainder, r0);
        BinaryPrimitives.WriteUInt64LittleEndian(remainder[8..], r1);
        BinaryPrimitives.WriteUInt64LittleEndian(remainder[16..], r2);
        BinaryPrimitives.WriteUInt64LittleEndian(remainder[24..], r3);
        remainder[.._degree].CopyTo(parity);
    }

    /// <summary>The divisor polynomial, highest power first with its leading 1 left out.</summary>
    private static byte[] BuildGenerator(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;

        // Multiply by (x - a^i) for each i, where a is 0x02, the generator of GF(256).
        byte root = 1;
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
}
