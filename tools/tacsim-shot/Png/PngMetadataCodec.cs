using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace TacSimShot.Png;

public sealed record PngTextChunk(string Keyword, string Text, bool Compressed);

/// <summary>
/// Standards-compliant RFC 2083 PNG chunk reader/writer for named UTF-8 iTXt metadata chunks
/// (both uncompressed and zlib-compressed) plus read support for legacy tEXt and zTXt chunks.
/// </summary>
public static class PngMetadataCodec
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : (c >> 1);
            table[n] = c;
        }
        return table;
    }

    public static uint ComputeCrc32(ReadOnlySpan<byte> typeBytes, ReadOnlySpan<byte> dataBytes)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in typeBytes)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (byte b in dataBytes)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    /// <summary>
    /// Injects (or replaces) named UTF-8 PNG iTXt chunks right before IEND in a valid PNG byte stream.
    /// </summary>
    public static byte[] InjectItxtChunks(byte[] sourcePng, IReadOnlyList<PngTextChunk> chunks)
    {
        ValidatePngSignature(sourcePng);

        var replaceKeywords = new HashSet<string>(chunks.Select(c => c.Keyword), StringComparer.Ordinal);
        using var output = new MemoryStream(sourcePng.Length + 4096);
        output.Write(PngSignature);

        int pos = 8;
        bool insertedBeforeIend = false;

        while (pos + 12 <= sourcePng.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(sourcePng.AsSpan(pos, 4));
            if (len > int.MaxValue || pos + 12 + (long)len > sourcePng.Length)
                throw new InvalidDataException($"Corrupt PNG chunk length {len} at offset {pos}.");

            string type = Encoding.ASCII.GetString(sourcePng, pos + 4, 4);
            int chunkTotal = 12 + (int)len;

            if (type == "IEND" && !insertedBeforeIend)
            {
                foreach (var c in chunks)
                    WriteItxtChunk(output, c);
                insertedBeforeIend = true;
            }

            // Skip existing chunks with the same keyword if replacing
            bool skip = false;
            if ((type == "iTXt" || type == "tEXt" || type == "zTXt") && len > 0)
            {
                ReadOnlySpan<byte> dataSpan = sourcePng.AsSpan(pos + 8, (int)len);
                int nul = dataSpan.IndexOf((byte)0);
                if (nul > 0)
                {
                    string existingKey = Encoding.Latin1.GetString(dataSpan[..nul]);
                    if (replaceKeywords.Contains(existingKey))
                        skip = true;
                }
            }

            if (!skip)
                output.Write(sourcePng, pos, chunkTotal);

            pos += chunkTotal;
            if (type == "IEND")
                break;
        }

        if (!insertedBeforeIend)
            throw new InvalidDataException("PNG stream ended without an IEND chunk.");

        return output.ToArray();
    }

    /// <summary>
    /// Reads all named text chunks (iTXt, tEXt, zTXt) from a PNG byte stream.
    /// </summary>
    public static Dictionary<string, PngTextChunk> ReadTextChunks(byte[] pngBytes)
    {
        ValidatePngSignature(pngBytes);
        var result = new Dictionary<string, PngTextChunk>(StringComparer.Ordinal);
        int pos = 8;

        while (pos + 12 <= pngBytes.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.AsSpan(pos, 4));
            if (len > int.MaxValue || pos + 12 + (long)len > pngBytes.Length)
                throw new InvalidDataException($"Corrupt PNG chunk length {len} at offset {pos}.");

            var typeSpan = pngBytes.AsSpan(pos + 4, 4);
            var dataSpan = pngBytes.AsSpan(pos + 8, (int)len);
            uint storedCrc = BinaryPrimitives.ReadUInt32BigEndian(pngBytes.AsSpan(pos + 8 + (int)len, 4));
            string type = Encoding.ASCII.GetString(typeSpan);

            if (type is "iTXt" or "tEXt" or "zTXt")
            {
                uint computedCrc = ComputeCrc32(typeSpan, dataSpan);
                if (computedCrc != storedCrc)
                    throw new InvalidDataException($"CRC mismatch in PNG {type} chunk at offset {pos}.");

                if (type == "iTXt" && TryParseItxt(dataSpan, out var itxt))
                    result[itxt.Keyword] = itxt;
                else if (type == "tEXt" && TryParseText(dataSpan, out var txt))
                    result[txt.Keyword] = txt;
                else if (type == "zTXt" && TryParseZtxt(dataSpan, out var ztxt))
                    result[ztxt.Keyword] = ztxt;
            }

            pos += 12 + (int)len;
            if (type == "IEND")
                break;
        }

        return result;
    }

    public static Dictionary<string, PngTextChunk> ReadTextChunksFromFile(string path) =>
        ReadTextChunksStreaming(path, keywords: null);

    /// <summary>
    /// Streams a PNG file on disk, seeking directly past pixel (<c>IDAT</c>) and other binary chunks
    /// so multi-megabyte screenshots do not allocate LOH pixel buffers when inspecting metadata.
    /// When <paramref name="keywords"/> is provided, only matching text chunks are decompressed.
    /// </summary>
    public static Dictionary<string, PngTextChunk> ReadTextChunksStreaming(
        string path,
        IReadOnlySet<string>? keywords = null)
    {
        var result = new Dictionary<string, PngTextChunk>(StringComparer.Ordinal);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> sig = stackalloc byte[8];
        if (fs.Read(sig) != 8 || !sig.SequenceEqual(PngSignature))
            throw new InvalidDataException("Input is not a valid PNG file.");

        Span<byte> header = stackalloc byte[8];
        const uint MaxTextChunkBytes = 32 * 1024 * 1024;

        while (fs.Position + 12 <= fs.Length)
        {
            if (fs.Read(header) != 8) break;
            uint len = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
            if (len > int.MaxValue || fs.Position + len + 4 > fs.Length)
                break;

            bool isItxt = header[4] == (byte)'i' && header[5] == (byte)'T' && header[6] == (byte)'X' && header[7] == (byte)'t';
            bool isText = header[4] == (byte)'t' && header[5] == (byte)'E' && header[6] == (byte)'X' && header[7] == (byte)'t';
            bool isZtxt = header[4] == (byte)'z' && header[5] == (byte)'T' && header[6] == (byte)'X' && header[7] == (byte)'t';
            bool isIend = header[4] == (byte)'I' && header[5] == (byte)'E' && header[6] == (byte)'N' && header[7] == (byte)'D';

            if ((isItxt || isText || isZtxt) && len <= MaxTextChunkBytes)
            {
                byte[] data = new byte[len];
                int read = 0;
                while (read < data.Length)
                {
                    int n = fs.Read(data, read, data.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                if (read == data.Length)
                {
                    // Skip decompression when caller requested specific keywords and this chunk doesn't match
                    bool shouldParse = true;
                    if (keywords != null)
                    {
                        int kEnd = Array.IndexOf(data, (byte)0);
                        if (kEnd <= 0)
                            shouldParse = false;
                        else
                        {
                            string kw = Encoding.Latin1.GetString(data, 0, kEnd);
                            shouldParse = keywords.Contains(kw);
                        }
                    }

                    if (shouldParse)
                    {
                        if (isItxt && TryParseItxt(data, out var itxt))
                            result[itxt.Keyword] = itxt;
                        else if (isText && TryParseText(data, out var txt))
                            result[txt.Keyword] = txt;
                        else if (isZtxt && TryParseZtxt(data, out var ztxt))
                            result[ztxt.Keyword] = ztxt;
                    }
                }
                fs.Seek(4, SeekOrigin.Current); // skip CRC
            }
            else
            {
                fs.Seek((long)len + 4, SeekOrigin.Current); // skip data + CRC
            }

            if (isIend)
                break;
        }

        return result;
    }

    private static void WriteItxtChunk(Stream output, PngTextChunk chunk)
    {
        ValidateKeyword(chunk.Keyword);

        byte[] keywordBytes = Encoding.Latin1.GetBytes(chunk.Keyword);
        byte[] rawUtf8 = Encoding.UTF8.GetBytes(chunk.Text);
        byte[] payloadText = chunk.Compressed ? ZlibCompress(rawUtf8) : rawUtf8;

        // iTXt layout:
        // Keyword (1..79 Latin-1) | 0x00 | CompressionFlag (0/1) | CompressionMethod (0) | LanguageTag ("") | 0x00 | TranslatedKeyword ("") | 0x00 | Text
        int dataLen = keywordBytes.Length + 1 + 1 + 1 + 1 + 1 + payloadText.Length;
        var data = new byte[dataLen];
        int o = 0;
        Buffer.BlockCopy(keywordBytes, 0, data, o, keywordBytes.Length); o += keywordBytes.Length;
        data[o++] = 0; // null after keyword
        data[o++] = chunk.Compressed ? (byte)1 : (byte)0;
        data[o++] = 0; // compression method 0 = zlib/deflate
        data[o++] = 0; // empty language tag terminator
        data[o++] = 0; // empty translated keyword terminator
        Buffer.BlockCopy(payloadText, 0, data, o, payloadText.Length);

        byte[] typeBytes = "iTXt"u8.ToArray();
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, (uint)data.Length);
        output.Write(lenBuf);
        output.Write(typeBytes);
        output.Write(data);

        uint crc = ComputeCrc32(typeBytes, data);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        output.Write(crcBuf);
    }

    private static bool TryParseItxt(ReadOnlySpan<byte> data, out PngTextChunk chunk)
    {
        chunk = null!;
        int kEnd = data.IndexOf((byte)0);
        if (kEnd <= 0 || kEnd + 5 > data.Length) return false;
        string keyword = Encoding.Latin1.GetString(data[..kEnd]);
        byte compFlag = data[kEnd + 1];
        byte compMethod = data[kEnd + 2];
        if (compFlag > 1 || compMethod != 0) return false;

        int afterLang = data[(kEnd + 3)..].IndexOf((byte)0);
        if (afterLang < 0) return false;
        int transStart = kEnd + 3 + afterLang + 1;
        if (transStart >= data.Length) return false;

        int afterTrans = data[transStart..].IndexOf((byte)0);
        if (afterTrans < 0) return false;
        int textStart = transStart + afterTrans + 1;
        ReadOnlySpan<byte> textBytes = data[textStart..];

        string text = compFlag == 1
            ? Encoding.UTF8.GetString(ZlibDecompress(textBytes))
            : Encoding.UTF8.GetString(textBytes);

        chunk = new PngTextChunk(keyword, text, compFlag == 1);
        return true;
    }

    private static bool TryParseText(ReadOnlySpan<byte> data, out PngTextChunk chunk)
    {
        chunk = null!;
        int kEnd = data.IndexOf((byte)0);
        if (kEnd <= 0) return false;
        string keyword = Encoding.Latin1.GetString(data[..kEnd]);
        string text = Encoding.Latin1.GetString(data[(kEnd + 1)..]);
        chunk = new PngTextChunk(keyword, text, false);
        return true;
    }

    private static bool TryParseZtxt(ReadOnlySpan<byte> data, out PngTextChunk chunk)
    {
        chunk = null!;
        int kEnd = data.IndexOf((byte)0);
        if (kEnd <= 0 || kEnd + 2 > data.Length || data[kEnd + 1] != 0) return false;
        string keyword = Encoding.Latin1.GetString(data[..kEnd]);
        string text = Encoding.Latin1.GetString(ZlibDecompress(data[(kEnd + 2)..]));
        chunk = new PngTextChunk(keyword, text, true);
        return true;
    }

    private static byte[] ZlibCompress(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var zs = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zs.Write(raw, 0, raw.Length);
        }
        return ms.ToArray();
    }

    private static byte[] ZlibDecompress(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray());
        using var zs = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zs.CopyTo(output);
        return output.ToArray();
    }

    private static void ValidatePngSignature(byte[] bytes)
    {
        if (bytes.Length < 24 || !bytes.AsSpan(0, 8).SequenceEqual(PngSignature))
            throw new InvalidDataException("Input is not a valid PNG file.");
    }

    private static void ValidateKeyword(string keyword)
    {
        if (string.IsNullOrEmpty(keyword) || keyword.Length > 79)
            throw new ArgumentException($"PNG chunk keyword must be 1..79 chars: '{keyword}'.", nameof(keyword));
        foreach (char c in keyword)
        {
            if (c < 0x20 || c > 0x7E)
                throw new ArgumentException($"PNG chunk keyword must use printable ASCII/Latin-1: '{keyword}'.", nameof(keyword));
        }
    }
}
