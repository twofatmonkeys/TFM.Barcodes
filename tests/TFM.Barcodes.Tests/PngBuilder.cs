using System.Buffers.Binary;
using System.IO.Compression;

namespace TFM.Barcodes.Tests;

/// <summary>
/// Writes PNG files, valid or deliberately broken, without using any of the library's own PNG
/// code, so a mistake shared by its writer and its decoder cannot hide.
/// </summary>
internal static class PngBuilder
{
    public static byte[] Build(int width, int height, byte bitDepth, byte colorType, byte[] filtered,
        byte[]? palette = null, byte[]? transparency = null, byte interlace = 0,
        byte compression = 0, byte filterMethod = 0)
    {
        using var output = new MemoryStream();
        Start(output);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        ihdr[10] = compression;
        ihdr[11] = filterMethod;
        ihdr[12] = interlace;
        Chunk(output, "IHDR", ihdr);

        if (palette is not null)
            Chunk(output, "PLTE", palette);
        if (transparency is not null)
            Chunk(output, "tRNS", transparency);

        Chunk(output, "IDAT", Zlib(filtered));
        Chunk(output, "IEND", []);
        return output.ToArray();
    }

    public static void Start(Stream output) => output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

    public static void Chunk(Stream output, string type, byte[] data)
    {
        var body = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, body);
        data.CopyTo(body, 4);

        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(word, PngReader.Crc32(body));
        output.Write(word);
    }

    public static byte[] Zlib(byte[] raw)
    {
        using var buffer = new MemoryStream();
        using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw);
        return buffer.ToArray();
    }
}
