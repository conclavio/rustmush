using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TacSimShot.Capture;

/// <summary>
/// Pure-C# standards-compliant GIF89a animated image encoder with adaptive 256-color
/// palette quantization (6×7×6 color cube + 4-level grayscale ramp for crisp dark UIs),
/// variable-width LZW compression, Netscape 2.0 infinite looping, and optional downscaling.
/// Zero external binary or NuGet dependencies.
/// </summary>
public sealed class AnimatedGifEncoder : IDisposable
{
    private readonly Stream _output;
    private readonly bool _leaveOpen;
    private readonly int _width;
    private readonly int _height;
    private readonly byte[] _globalPalette; // 256 * 3 bytes
    private bool _headerWritten;
    private bool _finished;
    private bool _disposed;

    public int FrameCount { get; private set; }

    public AnimatedGifEncoder(Stream output, int width, int height, bool leaveOpen = false)
    {
        if (width <= 0 || height <= 0 || width > 65535 || height > 65535)
            throw new ArgumentOutOfRangeException(nameof(width), "GIF dimensions must be 1..65535.");
        _output = output;
        _leaveOpen = leaveOpen;
        _width = width;
        _height = height;
        _globalPalette = BuildDarkUiAware256Palette();
    }

    public static void EncodeFrames(
        string outputGifPath,
        IReadOnlyList<(Bitmap Frame, int DelayMs)> frames,
        int maxWidth = 960)
    {
        if (frames.Count == 0)
            throw new ArgumentException("At least one frame is required to encode a GIF.", nameof(frames));

        (int dstW, int dstH) = ComputeScaledDimensions(frames[0].Frame.Width, frames[0].Frame.Height, maxWidth);

        using var fs = File.Create(outputGifPath);
        using var enc = new AnimatedGifEncoder(fs, dstW, dstH);
        foreach (var (frame, delayMs) in frames)
            enc.AddFrame(frame, delayMs);
        enc.Finish();
    }

    public static (int Width, int Height) ComputeScaledDimensions(int srcW, int srcH, int maxWidth)
    {
        int dstW = Math.Max(1, srcW);
        int dstH = Math.Max(1, srcH);
        if (maxWidth > 0 && dstW > maxWidth)
        {
            double scale = (double)maxWidth / dstW;
            dstW = Math.Max(16, maxWidth);
            dstH = Math.Max(16, (int)Math.Round(dstH * scale));
        }
        return (dstW, dstH);
    }

    public void AddFrame(Bitmap frame, int delayMs = 100)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_headerWritten) WriteHeader();

        Bitmap? owned = null;
        Bitmap src = frame;
        if (frame.Width != _width || frame.Height != _height || frame.PixelFormat != PixelFormat.Format32bppArgb)
        {
            owned = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(owned);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(frame, 0, 0, _width, _height);
            src = owned;
        }

        try
        {
            byte[] indices = QuantizeToIndices(src);
            int delayCentis = Math.Clamp((int)Math.Round(delayMs / 10.0), 2, 65535);

            // Graphic Control Extension (8 bytes)
            _output.WriteByte(0x21); // Extension Introducer
            _output.WriteByte(0xF9); // Graphic Control Label
            _output.WriteByte(0x04); // Block size
            _output.WriteByte(0x04); // Disposal: Do not dispose (0x04), no transparency
            WriteUInt16((ushort)delayCentis);
            _output.WriteByte(0x00); // Transparent color index (unused)
            _output.WriteByte(0x00); // Block terminator

            // Image Descriptor (10 bytes)
            _output.WriteByte(0x2C); // Image Separator
            WriteUInt16(0); // Left
            WriteUInt16(0); // Top
            WriteUInt16((ushort)_width);
            WriteUInt16((ushort)_height);
            _output.WriteByte(0x00); // Use Global Color Table, non-interlaced

            // LZW Minimum Code Size = 8 (for 256-color table)
            _output.WriteByte(8);
            WriteLzwCompressedData(indices, minCodeSize: 8);
            _output.WriteByte(0x00); // Block terminator
            FrameCount++;
        }
        finally
        {
            owned?.Dispose();
        }
    }

    public void Finish()
    {
        if (_finished) return;
        if (!_headerWritten) WriteHeader();
        _output.WriteByte(0x3B); // GIF Trailer
        _output.Flush();
        _finished = true;
    }

    private void WriteHeader()
    {
        // Header: "GIF89a"
        _output.Write("GIF89a"u8);

        // Logical Screen Descriptor
        WriteUInt16((ushort)_width);
        WriteUInt16((ushort)_height);
        // Packed: GCT flag=1 (0x80), Color Res=7 (0x70), Sort=0, Size of GCT=7 (2^(7+1)=256 colors) -> 0xF7
        _output.WriteByte(0xF7);
        _output.WriteByte(0x00); // Background color index
        _output.WriteByte(0x00); // Pixel aspect ratio

        // Global Color Table (768 bytes)
        _output.Write(_globalPalette, 0, _globalPalette.Length);

        // Netscape 2.0 Application Extension (infinite looping)
        _output.WriteByte(0x21);
        _output.WriteByte(0xFF);
        _output.WriteByte(11);
        _output.Write("NETSCAPE2.0"u8);
        _output.WriteByte(3);
        _output.WriteByte(1);
        WriteUInt16(0); // loop forever
        _output.WriteByte(0);

        _headerWritten = true;
    }

    /// <summary>
    /// Builds a 256-color palette: 216 (6×6×6) uniform RGB cube + 40 fine-grained dark-slate
    /// and grayscale entries so dark-mode TacSim/Studio/Terminal UIs render smoothly without banding.
    /// </summary>
    private static byte[] BuildDarkUiAware256Palette()
    {
        byte[] pal = new byte[256 * 3];
        int idx = 0;

        // 0..215: 6x6x6 RGB cube
        for (int r = 0; r < 6; r++)
        {
            for (int g = 0; g < 6; g++)
            {
                for (int b = 0; b < 6; b++)
                {
                    pal[idx * 3] = (byte)(r * 51);
                    pal[idx * 3 + 1] = (byte)(g * 51);
                    pal[idx * 3 + 2] = (byte)(b * 51);
                    idx++;
                }
            }
        }

        // 216..239: 24-step grayscale ramp (great for dark UI text & borders)
        for (int i = 0; i < 24; i++)
        {
            byte v = (byte)Math.Clamp(8 + i * 10, 0, 255);
            pal[idx * 3] = v;
            pal[idx * 3 + 1] = v;
            pal[idx * 3 + 2] = v;
            idx++;
        }

        // 240..255: 16 dark-navy/slate UI background tints common in TacSim & Studio
        for (int i = 0; i < 16; i++)
        {
            pal[idx * 3] = (byte)Math.Clamp(8 + i * 3, 0, 255);
            pal[idx * 3 + 1] = (byte)Math.Clamp(12 + i * 4, 0, 255);
            pal[idx * 3 + 2] = (byte)Math.Clamp(20 + i * 6, 0, 255);
            idx++;
        }

        return pal;
    }

    private byte[] QuantizeToIndices(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        byte[] indices = new byte[w * h];
        byte[] row = new byte[w * 4];

        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, row.Length);
                int dstOff = y * w;
                for (int x = 0; x < w; x++)
                {
                    int b = row[x * 4];
                    int g = row[x * 4 + 1];
                    int r = row[x * 4 + 2];

                    // Fast candidate: nearest 6x6x6 cube entry
                    int ri = (r + 25) / 51;
                    int gi = (g + 25) / 51;
                    int bi = (b + 25) / 51;
                    int bestIdx = ri * 36 + gi * 6 + bi;
                    int dr = r - ri * 51, dg = g - gi * 51, db = b - bi * 51;
                    int bestDist = dr * dr + dg * dg + db * db;

                    // Also check grayscale + dark-slate UI entries (216..255) for exact dark tone fidelity
                    if (bestDist > 24)
                    {
                        for (int k = 216; k < 256; k++)
                        {
                            int cr = r - _globalPalette[k * 3];
                            int cg = g - _globalPalette[k * 3 + 1];
                            int cb = b - _globalPalette[k * 3 + 2];
                            int dist = cr * cr + cg * cg + cb * cb;
                            if (dist < bestDist)
                            {
                                bestDist = dist;
                                bestIdx = k;
                            }
                        }
                    }

                    indices[dstOff + x] = (byte)bestIdx;
                }
            }
        }
        finally
        {
            bmp.UnlockBits(bd);
        }

        return indices;
    }

    private void WriteLzwCompressedData(byte[] indices, int minCodeSize)
    {
        int clearCode = 1 << minCodeSize;
        int eoiCode = clearCode + 1;
        int nextCode = eoiCode + 1;
        int codeSize = minCodeSize + 1;
        int maxCodeForSize = 1 << codeSize;

        // Open-addressed hash table for (prefix << 8 | suffix) -> code (fast & zero-allocation per pixel)
        const int tableSize = 8192; // power of 2, > 4096
        int[] keys = new int[tableSize];
        short[] vals = new short[tableSize];
        Array.Fill(keys, -1);

        var writer = new LzwSubBlockBitWriter(_output);
        writer.WriteBits(clearCode, codeSize);

        if (indices.Length > 0)
        {
            int prefix = indices[0];
            for (int i = 1; i < indices.Length; i++)
            {
                int k = indices[i];
                int key = (prefix << 8) | k;
                int slot = ((prefix << 5) ^ k) & (tableSize - 1);
                int found = -1;

                while (keys[slot] != -1)
                {
                    if (keys[slot] == key)
                    {
                        found = vals[slot];
                        break;
                    }
                    slot = (slot + 1) & (tableSize - 1);
                }

                if (found >= 0)
                {
                    prefix = found;
                }
                else
                {
                    writer.WriteBits(prefix, codeSize);

                    if (nextCode < 4096)
                    {
                        keys[slot] = key;
                        vals[slot] = (short)nextCode++;
                        if (nextCode > maxCodeForSize && codeSize < 12)
                        {
                            codeSize++;
                            maxCodeForSize = 1 << codeSize;
                        }
                    }
                    else
                    {
                        writer.WriteBits(clearCode, codeSize);
                        Array.Fill(keys, -1);
                        nextCode = eoiCode + 1;
                        codeSize = minCodeSize + 1;
                        maxCodeForSize = 1 << codeSize;
                    }

                    prefix = k;
                }
            }

            writer.WriteBits(prefix, codeSize);
            // If the final dictionary entry filled maxCodeForSize, decoders bump codeSize
            // right after consuming prefix, so EOI must be emitted at the incremented bit width.
            if (nextCode == maxCodeForSize && codeSize < 12)
                codeSize++;
        }

        writer.WriteBits(eoiCode, codeSize);
        writer.Flush();
    }

    private void WriteUInt16(ushort value)
    {
        _output.WriteByte((byte)(value & 0xFF));
        _output.WriteByte((byte)((value >> 8) & 0xFF));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_finished)
        {
            try { Finish(); } catch { }
        }
        if (!_leaveOpen)
            _output.Dispose();
    }

    private sealed class LzwSubBlockBitWriter
    {
        private readonly Stream _stream;
        private readonly byte[] _block = new byte[255];
        private int _blockLen;
        private int _bitBuf;
        private int _bitCount;

        public LzwSubBlockBitWriter(Stream stream) => _stream = stream;

        public void WriteBits(int code, int bitWidth)
        {
            _bitBuf |= code << _bitCount;
            _bitCount += bitWidth;
            while (_bitCount >= 8)
            {
                _block[_blockLen++] = (byte)(_bitBuf & 0xFF);
                _bitBuf >>= 8;
                _bitCount -= 8;
                if (_blockLen == 255) FlushBlock();
            }
        }

        public void Flush()
        {
            if (_bitCount > 0)
            {
                _block[_blockLen++] = (byte)(_bitBuf & 0xFF);
                _bitBuf = 0;
                _bitCount = 0;
            }
            if (_blockLen > 0) FlushBlock();
        }

        private void FlushBlock()
        {
            _stream.WriteByte((byte)_blockLen);
            _stream.Write(_block, 0, _blockLen);
            _blockLen = 0;
        }
    }
}
