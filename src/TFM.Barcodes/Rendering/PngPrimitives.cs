using System.Buffers.Binary;

namespace TFM.Barcodes;

/// <summary>
/// The pieces of the PNG container format shared by the writer and the logo decoder: the
/// signature, chunk framing and the two checksums.
/// </summary>
internal static class PngPrimitives
{
    public static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // ---- writing -------------------------------------------------------------------------------

    /// <summary>
    /// Starts a chunk whose length is not known yet, returning the position to hand to
    /// <see cref="EndChunk"/> once its data has been written.
    /// </summary>
    public static int BeginChunk(MemoryStream output, ReadOnlySpan<byte> type)
    {
        var start = (int)output.Position;
        WriteUInt32(output, 0);
        output.Write(type);
        return start;
    }

    /// <summary>Fills in the length of a chunk and appends its CRC.</summary>
    public static void EndChunk(MemoryStream output, int start)
    {
        // The CRC covers the type and the data, but not the length.
        var chunk = output.GetBuffer().AsSpan(start, (int)output.Position - start);
        BinaryPrimitives.WriteInt32BigEndian(chunk, chunk.Length - 8);
        WriteUInt32(output, Crc32(chunk[4..]));
    }

    public static void WriteChunk(MemoryStream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var start = BeginChunk(output, type);
        output.Write(data);
        EndChunk(output, start);
    }

    public static void WriteHeader(MemoryStream output, int width, int height, byte bitDepth, byte colourType)
    {
        output.Write(Signature);

        // The last three bytes are deflate compression, adaptive filtering and no interlacing.
        Span<byte> header = [0, 0, 0, 0, 0, 0, 0, 0, bitDepth, colourType, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        WriteChunk(output, "IHDR"u8, header);
    }

    private static void WriteUInt32(MemoryStream output, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        output.Write(buffer);
    }

    // ---- checksums -----------------------------------------------------------------------------

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var bit = 0; bit < 8; bit++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var table = CrcTable;
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
            crc = table[(byte)(crc ^ b)] ^ (crc >> 8);

        return crc ^ 0xFFFFFFFFu;
    }

    public static uint Adler32(ReadOnlySpan<byte> data)
    {
        const uint Modulus = 65521;

        // The most bytes that can be summed before b could overflow, so the division happens once
        // for each block instead of once for each byte.
        const int MaxBlock = 5552;

        uint a = 1, b = 0;
        while (!data.IsEmpty)
        {
            var block = data[..Math.Min(MaxBlock, data.Length)];
            data = data[block.Length..];

            foreach (var value in block)
            {
                a += value;
                b += a;
            }
            a %= Modulus;
            b %= Modulus;
        }

        return (b << 16) | a;
    }
}
