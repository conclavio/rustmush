using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TacSimShot.Capture;

public sealed class DecodedVideoFrame : IDisposable
{
    public required Bitmap Bitmap { get; init; }
    public double TimeSeconds { get; init; }
    public long TimestampHns { get; init; }
    public long DurationHns { get; init; }
    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// Zero-dependency Windows Media Foundation MP4 video decoder built on IMFSourceReader.
/// Decodes H.264/MP4 frames directly to BGRA32 Bitmaps for in-studio scrubbing, trimming,
/// keyframe extraction, and animated GIF export without requiring ffmpeg.
/// </summary>
public sealed class MediaFoundationVideoReader : IDisposable
{
    private const uint MF_VERSION = 0x00020070;
    private const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC;
    private const uint MF_SOURCE_READER_MEDIASOURCE = 0xFFFFFFFF;
    private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
    private const uint MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED = 0x00000020;

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MF_PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    private static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");

    private IMFSourceReader? _reader;
    private bool _mfStarted;
    private bool _disposed;
    private int _stride;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public double DurationSeconds { get; private set; }
    public double Fps { get; private set; } = 24.0;
    public string FilePath { get; }

    public MediaFoundationVideoReader(string mp4Path)
    {
        FilePath = Path.GetFullPath(mp4Path);
        if (!File.Exists(FilePath))
            throw new FileNotFoundException($"Video file not found: {FilePath}", FilePath);

        CheckHr(MFStartup(MF_VERSION, 0), "MFStartup");
        _mfStarted = true;

        IMFAttributes? attrs = null;
        IMFMediaType? rgbType = null;
        try
        {
            CheckHr(MFCreateAttributes(out attrs, 1), "MFCreateAttributes");
            Guid procKey = MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING;
            CheckHr(attrs.SetUINT32(ref procKey, 1u), "EnableVideoProcessing");

            CheckHr(MFCreateSourceReaderFromURL(FilePath, attrs, out _reader), "MFCreateSourceReaderFromURL");

            // Request decoded RGB32 (BGRA32) output
            CheckHr(MFCreateMediaType(out rgbType), "MFCreateMediaType");
            Guid majorKey = MF_MT_MAJOR_TYPE;
            Guid videoGuid = MFMediaType_Video;
            CheckHr(rgbType.SetGUID(ref majorKey, ref videoGuid), "SetMajorType");
            Guid subKey = MF_MT_SUBTYPE;
            Guid rgb32 = MFVideoFormat_RGB32;
            CheckHr(rgbType.SetGUID(ref subKey, ref rgb32), "SetSubtypeRGB32");
            CheckHr(_reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, rgbType), "SetCurrentMediaType");

            RefreshFormatInfo();
            ReadDuration();
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            if (rgbType != null) Marshal.ReleaseComObject(rgbType);
            if (attrs != null) Marshal.ReleaseComObject(attrs);
        }
    }

    public DecodedVideoFrame? ReadFrameAt(double targetSeconds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long seekHns = Math.Max(0L, (long)(Math.Clamp(targetSeconds, 0, Math.Max(0, DurationSeconds)) * 10_000_000.0));
        SeekToHns(seekHns);

        DecodedVideoFrame? best = null;
        for (int guard = 0; guard < 180; guard++)
        {
            var next = ReadNextFrame();
            if (next == null) break;

            if (best != null && next.TimestampHns > seekHns)
            {
                // Keep whichever is closer to target
                if (Math.Abs(next.TimestampHns - seekHns) < Math.Abs(best.TimestampHns - seekHns))
                {
                    best.Dispose();
                    return next;
                }
                next.Dispose();
                return best;
            }

            best?.Dispose();
            best = next;
            if (best.TimestampHns >= seekHns)
                return best;
        }

        return best;
    }

    public List<DecodedVideoFrame> ReadFramesInRange(double startSeconds, double endSeconds, int maxFps = 24, int maxFrames = 600)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        double clampedStart = Math.Max(0, startSeconds);
        double clampedEnd = endSeconds > clampedStart ? endSeconds : Math.Max(clampedStart + 0.1, DurationSeconds);
        long startHns = (long)(clampedStart * 10_000_000.0);
        long endHns = (long)(clampedEnd * 10_000_000.0);
        long minStepHns = maxFps > 0 ? 10_000_000L / maxFps : 0L;

        SeekToHns(startHns);

        var frames = new List<DecodedVideoFrame>();
        long lastAcceptedHns = long.MinValue;

        while (frames.Count < maxFrames)
        {
            var frame = ReadNextFrame();
            if (frame == null) break;

            if (frame.TimestampHns + frame.DurationHns < startHns && frames.Count == 0)
            {
                frame.Dispose();
                continue;
            }
            if (frame.TimestampHns > endHns && frames.Count > 0)
            {
                frame.Dispose();
                break;
            }

            if (lastAcceptedHns != long.MinValue && minStepHns > 0 && (frame.TimestampHns - lastAcceptedHns) < minStepHns - 50_000L)
            {
                frame.Dispose();
                continue;
            }

            lastAcceptedHns = frame.TimestampHns;
            frames.Add(frame);
        }

        return frames;
    }

    public DecodedVideoFrame? ReadNextFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_reader == null) return null;

        while (true)
        {
            int hr = _reader.ReadSample(
                MF_SOURCE_READER_FIRST_VIDEO_STREAM,
                0,
                out _,
                out uint flags,
                out long timestampHns,
                out IMFSample? sample);
            CheckHr(hr, "ReadSample");

            if ((flags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0)
                RefreshFormatInfo();

            if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                return null;
            }

            if (sample == null)
                continue;

            try
            {
                long durHns = 0;
                try { sample.GetSampleDuration(out durHns); } catch { }
                if (durHns <= 0) durHns = (long)(10_000_000.0 / Math.Max(1.0, Fps));

                CheckHr(sample.ConvertToContiguousBuffer(out IMFMediaBuffer buffer), "ConvertToContiguousBuffer");
                try
                {
                    CheckHr(buffer.Lock(out IntPtr srcPtr, out _, out uint curLen), "Buffer.Lock");
                    try
                    {
                        var bmp = CopyFrameToBitmap(srcPtr, (int)curLen, Width, Height, _stride);
                        return new DecodedVideoFrame
                        {
                            Bitmap = bmp,
                            TimestampHns = Math.Max(0, timestampHns),
                            TimeSeconds = Math.Max(0, timestampHns / 10_000_000.0),
                            DurationHns = durHns
                        };
                    }
                    finally
                    {
                        buffer.Unlock();
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(buffer);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(sample);
            }
        }
    }

    private void SeekToHns(long hns)
    {
        if (_reader == null) return;
        var pv = PropVariant.FromInt64(hns);
        Guid timeFormatNull = Guid.Empty;
        try
        {
            _reader.SetCurrentPosition(ref timeFormatNull, ref pv);
        }
        finally
        {
            pv.Clear();
        }
    }

    private void RefreshFormatInfo()
    {
        if (_reader == null) return;
        CheckHr(_reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, out IMFMediaType currentType), "GetCurrentMediaType");
        try
        {
            Guid sizeKey = MF_MT_FRAME_SIZE;
            CheckHr(currentType.GetUINT64(ref sizeKey, out ulong packedSize), "GetFrameSize");
            Width = (int)(packedSize >> 32);
            Height = (int)(packedSize & 0xFFFFFFFF);

            Guid rateKey = MF_MT_FRAME_RATE;
            if (currentType.GetUINT64(ref rateKey, out ulong packedRate) == 0)
            {
                uint num = (uint)(packedRate >> 32);
                uint den = (uint)(packedRate & 0xFFFFFFFF);
                if (num > 0 && den > 0) Fps = (double)num / den;
            }

            Guid strideKey = MF_MT_DEFAULT_STRIDE;
            if (currentType.GetUINT32(ref strideKey, out uint rawStride) == 0)
                _stride = unchecked((int)rawStride);
            else
                _stride = Width * 4;
            if (_stride == 0) _stride = Width * 4;
        }
        finally
        {
            Marshal.ReleaseComObject(currentType);
        }
    }

    private void ReadDuration()
    {
        if (_reader == null) return;
        Guid durKey = MF_PD_DURATION;
        var pv = new PropVariant();
        try
        {
            if (_reader.GetPresentationAttribute(MF_SOURCE_READER_MEDIASOURCE, ref durKey, out pv) == 0)
            {
                long hns = pv.AsInt64();
                if (hns > 0) DurationSeconds = hns / 10_000_000.0;
            }
        }
        finally
        {
            pv.Clear();
        }
    }

    private static Bitmap CopyFrameToBitmap(IntPtr srcPtr, int byteLen, int width, int height, int stride)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        int absStride = Math.Abs(stride);
        int rowBytes = Math.Min(width * 4, absStride);
        bool bottomUp = stride < 0;

        byte[] rowBuf = new byte[rowBytes];
        var bd = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                int srcRow = bottomUp ? (height - 1 - y) : y;
                int srcOff = srcRow * absStride;
                if (srcOff + rowBytes > byteLen) break;
                Marshal.Copy(srcPtr + srcOff, rowBuf, 0, rowBytes);
                // Ensure opaque alpha (RGB32 leaves alpha byte 0)
                for (int i = 3; i < rowBytes; i += 4) rowBuf[i] = 255;
                Marshal.Copy(rowBuf, 0, bd.Scan0 + y * bd.Stride, rowBytes);
            }
        }
        finally
        {
            bmp.UnlockBits(bd);
        }
        return bmp;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_reader != null)
        {
            Marshal.ReleaseComObject(_reader);
            _reader = null;
        }
        if (_mfStarted)
        {
            MFShutdown();
            _mfStarted = false;
        }
    }

    private static void CheckHr(int hr, string op)
    {
        if (hr < 0)
            throw new COMException($"Media Foundation {op} failed (HRESULT 0x{hr:X8}).", hr);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public long hVal;
        [FieldOffset(8)] public ulong uhVal;

        public static PropVariant FromInt64(long value) => new() { vt = 20 /* VT_I8 */, hVal = value };
        public readonly long AsInt64() => vt == 21 /* VT_UI8 */ ? (long)uhVal : hVal;
        public void Clear() => PropVariantClear(ref this);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(string pwszURL, IMFAttributes? pAttributes, out IMFSourceReader ppSourceReader);

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")]
    private interface IMFAttributes
    {
        [PreserveSig] int GetItem(ref Guid guidKey, IntPtr pValue);
        [PreserveSig] int GetItemType(ref Guid guidKey, out int pType);
        [PreserveSig] int CompareItem(ref Guid guidKey, IntPtr Value, out bool pbResult);
        [PreserveSig] int Compare(IMFAttributes pTheirs, int MatchType, out bool pbResult);
        [PreserveSig] int GetUINT32(ref Guid guidKey, out uint punValue);
        [PreserveSig] int GetUINT64(ref Guid guidKey, out ulong punValue);
        [PreserveSig] int GetDouble(ref Guid guidKey, out double pfValue);
        [PreserveSig] int GetGUID(ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] int GetStringLength(ref Guid guidKey, out uint pcchLength);
        [PreserveSig] int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] int GetBlob(ref Guid guidKey, byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int SetItem(ref Guid guidKey, IntPtr Value);
        [PreserveSig] int DeleteItem(ref Guid guidKey);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64(ref Guid guidKey, ulong unValue);
        [PreserveSig] int SetDouble(ref Guid guidKey, double fValue);
        [PreserveSig] int SetGUID(ref Guid guidKey, ref Guid guidValue);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
    private interface IMFMediaType : IMFAttributes
    {
        [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
        [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr Value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int MatchType, out bool pbResult);
        [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob(ref Guid guidKey, byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
        [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr Value);
        [PreserveSig] new int DeleteItem(ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
    private interface IMFSample : IMFAttributes
    {
        [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
        [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr Value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int MatchType, out bool pbResult);
        [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob(ref Guid guidKey, byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
        [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr Value);
        [PreserveSig] new int DeleteItem(ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
        [PreserveSig] int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] int SetBlob(ref Guid guidKey, byte[] pBuf, uint cbBufSize);
        [PreserveSig] int SetUnknown(ref Guid guidKey, IntPtr pUnknown);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint pcItems);
        [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] int CopyAllItems(IMFAttributes pDest);

        // IMFSample own methods
        [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
        [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
        [PreserveSig] int GetSampleTime(out long phnsSampleTime);
        [PreserveSig] int SetSampleTime(long hnsSampleTime);
        [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
        [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
        [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
        [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("045fa593-8799-42b8-bc8d-8968c6453507")]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
        [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
        [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993")]
    private interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint dwStreamIndex, out bool pfSelected);
        [PreserveSig] int SetStreamSelection(uint dwStreamIndex, bool fSelected);
        [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
        [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
        [PreserveSig] int SetCurrentPosition(ref Guid guidTimeFormat, ref PropVariant varPosition);
        [PreserveSig] int ReadSample(uint dwStreamIndex, uint dwControlFlags, out uint pdwActualStreamIndex, out uint pdwStreamFlags, out long pllTimestamp, out IMFSample? ppSample);
        [PreserveSig] int Flush(uint dwStreamIndex);
        [PreserveSig] int GetServiceForStream(uint dwStreamIndex, ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
        [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, ref Guid guidAttribute, out PropVariant pvarAttribute);
    }
}
