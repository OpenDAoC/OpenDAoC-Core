using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace OpenDAoC.Pathing;

/// <summary>
/// Optional trailer after the normal Detour tile stream. Native Detour reads
/// exactly numTiles, so the base NAV remains compatible with inspection tools.
/// Layout: gzip JSON, ASCII BTKWST01, little-endian Int64 compressed byte count.
/// The JSON SHA256 covers only the original Detour stream, before this trailer.
/// </summary>
public static class KeepWallStateArchive
{
    public static bool HasStates(string navPath)
    {
        using var stream = File.OpenRead(navPath);
        return GetPayloadLength(stream) >= 0 || File.Exists(Path.ChangeExtension(navPath, ".keepstates.json"));
    }

    internal static (string Json, string NavHash) Read(string navPath)
    {
        using var stream = File.OpenRead(navPath);
        long length = GetPayloadLength(stream);
        long baseLength = length < 0 ? stream.Length : stream.Length - length - 16;
        stream.Position = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];
        for (long remaining = baseLength; remaining > 0;)
        {
            int count = stream.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (count == 0) throw new EndOfStreamException();
            hash.AppendData(buffer, 0, count);
            remaining -= count;
        }
        string json;
        if (length < 0) json = File.ReadAllText(Path.ChangeExtension(navPath, ".keepstates.json"));
        else
        {
            byte[] compressed = new byte[checked((int)length)];
            stream.ReadExactly(compressed);
            using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
            using var output = new MemoryStream();
            int count;
            while ((count = gzip.Read(buffer)) != 0)
            {
                if (output.Length + count > 128 * 1024 * 1024) throw new InvalidDataException("Wall-state catalog exceeds safety limit.");
                output.Write(buffer, 0, count);
            }
            json = Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
        }
        return (json, Convert.ToHexString(hash.GetHashAndReset()));
    }

    private static long GetPayloadLength(FileStream stream)
    {
        if (stream.Length < 16) return -1;
        stream.Position = stream.Length - 16;
        Span<byte> footer = stackalloc byte[16];
        stream.ReadExactly(footer);
        if (!footer[..8].SequenceEqual("BTKWST01"u8)) return -1;
        long length = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(footer[8..]);
        if (length <= 0 || length > 64 * 1024 * 1024 || length > stream.Length - 56)
            throw new InvalidDataException("Invalid embedded wall-state trailer.");
        return length;
    }
}