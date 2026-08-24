using System.Buffers.Binary;
using System.IO.Compression;

namespace TFM.Barcodes;

/// <summary>
/// The pieces of the PNG container format shared by the writer and the logo decoder: chunk
/// framing, the two checksums, and zlib framing around deflate.
/// </summary>
internal static class PngPrimitives
{
    public static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static void WriteChunk(Stream output, string type, Action<MemoryStream> writeData)
    {
        using var data = new MemoryStream();
        writeData(data);
        var payload = data.ToArray();

        WriteInt(output, payload.Length);

        var typeBytes = new byte[4];
        for (var i = 0; i < 4; i++)
            typeBytes[i] = (byte)type[i];

        output.Write(typeBytes);
        output.Write(payload);

        // The CRC covers the type and the data, but not the length.
        var crc = Crc32(typeBytes, payload);
        WriteInt(output, unchecked((int)crc));
    }

    public static void WriteInt(Stream output, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        output.Write(buffer);
    }

    /// <summary>Wraps raw deflate output in the zlib framing PNG requires.</summary>
    public static byte[] Deflate(byte[] raw)
    {
        using var buffer = new MemoryStream();

        // zlib header: deflate, 32K window, default level. 0x78 0x01 satisfies the mod-31 check.
        buffer.WriteByte(0x78);
        buffer.WriteByte(0x01);

        using (var deflate = new DeflateStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(raw);

        // zlib trailer: Adler-32 of the uncompressed data, big-endian.
        WriteInt(buffer, unchecked((int)Adler32(raw)));

        return buffer.ToArray();
    }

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

    public static uint Crc32(byte[] first, byte[] second)
    {
        var crc = 0xFFFFFFFFu;

        foreach (var b in first)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

        foreach (var b in second)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

        return crc ^ 0xFFFFFFFFu;
    }

    public static uint Adler32(ReadOnlySpan<byte> data)
    {
        const uint Modulus = 65521;
        uint a = 1, b = 0;

        foreach (var value in data)
        {
            a = (a + value) % Modulus;
            b = (b + a) % Modulus;
        }

        return (b << 16) | a;
    }
}
