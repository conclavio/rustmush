using System.Runtime.InteropServices;

namespace TacSimShot.Capture;

/// <summary>
/// Zero-dependency Windows Media Foundation H.264 MP4 video writer built on IMFSinkWriter.
/// Encodes top-down BGRA32 frames directly to an MP4 container in real time using hardware
/// transforms when available, with automatic fallback to Microsoft's built-in software H.264 MFT.
/// </summary>
public sealed class MediaFoundationVideoWriter : IDisposable
{
    private const uint MF_VERSION = 0x00020070;

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid MF_TRANSCODE_CONTAINERTYPE = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");
    private static readonly Guid MFTranscodeContainerType_MPEG4 = new("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");

    private static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");

    private IMFSinkWriter? _writer;
    private uint _streamIndex;
    private bool _mfStarted;
    private bool _finalized;
    private bool _disposed;
    private long _lastTimestampHns = -1;

    public int Width { get; }
    public int Height { get; }
    public int Fps { get; }
    public int FramesWritten { get; private set; }
    public bool UsingHardwareEncoder { get; private set; }
    public string OutputPath { get; }

    public MediaFoundationVideoWriter(string outputPath, int width, int height, int fps = 24)
    {
        if (width < 16 || height < 16 || (width & 1) != 0 || (height & 1) != 0)
            throw new ArgumentException($"H.264 MP4 requires even dimensions >= 16x16 (got {width}x{height}).");

        OutputPath = Path.GetFullPath(outputPath);
        Width = width;
        Height = height;
        Fps = Math.Clamp(fps, 5, 60);

        CheckHr(MFStartup(MF_VERSION, 0), "MFStartup");
        _mfStarted = true;

        try
        {
            if (!TryInitializeWriter(enableHardware: true, out Exception? hwError))
            {
                if (!TryInitializeWriter(enableHardware: false, out Exception? swError))
                    throw new InvalidOperationException(
                        $"Failed to initialize Windows Media Foundation H.264 writer ({width}x{height} @ {Fps}fps). " +
                        $"HW: {hwError?.Message}; SW: {swError?.Message}");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private bool TryInitializeWriter(bool enableHardware, out Exception? error)
    {
        error = null;
        IMFAttributes? attrs = null;
        IMFSinkWriter? writer = null;
        IMFMediaType? outType = null;
        IMFMediaType? inType = null;

        try
        {
            CheckHr(MFCreateAttributes(out attrs, 2), "MFCreateAttributes");
            Guid hwKey = MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS;
            CheckHr(attrs.SetUINT32(ref hwKey, enableHardware ? 1u : 0u), "SetHardwareTransforms");
            Guid containerKey = MF_TRANSCODE_CONTAINERTYPE;
            Guid mp4Container = MFTranscodeContainerType_MPEG4;
            CheckHr(attrs.SetGUID(ref containerKey, ref mp4Container), "SetMp4ContainerType");

            CheckHr(MFCreateSinkWriterFromURL(OutputPath, IntPtr.Zero, attrs, out writer), "MFCreateSinkWriterFromURL");

            // Output: H.264 video stream inside MP4 container
            CheckHr(MFCreateMediaType(out outType), "MFCreateMediaType(out)");
            Guid kMaj = MF_MT_MAJOR_TYPE, vVid = MFMediaType_Video;
            Guid kSub = MF_MT_SUBTYPE, vH264 = MFVideoFormat_H264;
            Guid kBr = MF_MT_AVG_BITRATE, kInt = MF_MT_INTERLACE_MODE;
            Guid kSz = MF_MT_FRAME_SIZE, kFr = MF_MT_FRAME_RATE, kPar = MF_MT_PIXEL_ASPECT_RATIO;

            uint bitrate = (uint)Math.Clamp((long)Width * Height * 4L, 2_000_000L, 16_000_000L);
            CheckHr(outType.SetGUID(ref kMaj, ref vVid), "Out.MajorType");
            CheckHr(outType.SetGUID(ref kSub, ref vH264), "Out.SubType");
            CheckHr(outType.SetUINT32(ref kBr, bitrate), "Out.Bitrate");
            CheckHr(outType.SetUINT32(ref kInt, 2), "Out.InterlaceProgressive");
            CheckHr(outType.SetUINT64(ref kSz, Pack((uint)Width, (uint)Height)), "Out.FrameSize");
            CheckHr(outType.SetUINT64(ref kFr, Pack((uint)Fps, 1)), "Out.FrameRate");
            CheckHr(outType.SetUINT64(ref kPar, Pack(1, 1)), "Out.PixelAspect");
            CheckHr(writer.AddStream(outType, out uint streamIndex), "AddStream");

            // Input: top-down BGRA32 (positive default stride = Width * 4)
            CheckHr(MFCreateMediaType(out inType), "MFCreateMediaType(in)");
            Guid vRgb = MFVideoFormat_RGB32;
            Guid kStride = MF_MT_DEFAULT_STRIDE;
            CheckHr(inType.SetGUID(ref kMaj, ref vVid), "In.MajorType");
            CheckHr(inType.SetGUID(ref kSub, ref vRgb), "In.SubType");
            CheckHr(inType.SetUINT32(ref kInt, 2), "In.InterlaceProgressive");
            CheckHr(inType.SetUINT64(ref kSz, Pack((uint)Width, (uint)Height)), "In.FrameSize");
            CheckHr(inType.SetUINT64(ref kFr, Pack((uint)Fps, 1)), "In.FrameRate");
            CheckHr(inType.SetUINT64(ref kPar, Pack(1, 1)), "In.PixelAspect");
            CheckHr(inType.SetUINT32(ref kStride, (uint)(Width * 4)), "In.DefaultStride");
            CheckHr(writer.SetInputMediaType(streamIndex, inType, null), "SetInputMediaType");

            CheckHr(writer.BeginWriting(), "BeginWriting");

            _writer = writer;
            _streamIndex = streamIndex;
            UsingHardwareEncoder = enableHardware;
            writer = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
        finally
        {
            if (inType != null) Marshal.ReleaseComObject(inType);
            if (outType != null) Marshal.ReleaseComObject(outType);
            if (attrs != null) Marshal.ReleaseComObject(attrs);
            if (writer != null) Marshal.ReleaseComObject(writer);
        }
    }

    /// <summary>
    /// Writes a single top-down BGRA32 frame (Length == Width * Height * 4) with timestamp &amp; duration in 100-ns units.
    /// </summary>
    public void WriteFrameBgra(byte[] bgraPixels, long sampleTimeHns, long durationHns)
    {
        if (_disposed || _finalized || _writer == null)
            throw new ObjectDisposedException(nameof(MediaFoundationVideoWriter));

        int expectedBytes = Width * Height * 4;
        if (bgraPixels.Length < expectedBytes)
            throw new ArgumentException($"Expected at least {expectedBytes} BGRA bytes, got {bgraPixels.Length}.", nameof(bgraPixels));

        // Enforce strictly monotonic sample timestamps for valid MP4 muxing
        if (sampleTimeHns <= _lastTimestampHns)
            sampleTimeHns = _lastTimestampHns + 10_000; // +1 ms floor
        _lastTimestampHns = sampleTimeHns;

        IMFMediaBuffer? buffer = null;
        IMFSample? sample = null;
        try
        {
            CheckHr(MFCreateMemoryBuffer((uint)expectedBytes, out buffer), "MFCreateMemoryBuffer");
            CheckHr(buffer.Lock(out IntPtr dstPtr, out _, out _), "Buffer.Lock");
            try
            {
                Marshal.Copy(bgraPixels, 0, dstPtr, expectedBytes);
            }
            finally
            {
                buffer.Unlock();
            }
            CheckHr(buffer.SetCurrentLength((uint)expectedBytes), "Buffer.SetCurrentLength");

            CheckHr(MFCreateSample(out sample), "MFCreateSample");
            CheckHr(sample.AddBuffer(buffer), "Sample.AddBuffer");
            CheckHr(sample.SetSampleTime(sampleTimeHns), "Sample.SetSampleTime");
            CheckHr(sample.SetSampleDuration(Math.Max(10_000, durationHns)), "Sample.SetSampleDuration");
            CheckHr(_writer.WriteSample(_streamIndex, sample), "WriteSample");
            FramesWritten++;
        }
        finally
        {
            if (sample != null) Marshal.ReleaseComObject(sample);
            if (buffer != null) Marshal.ReleaseComObject(buffer);
        }
    }

    public void Finish()
    {
        if (_disposed || _finalized || _writer == null) return;
        _finalized = true;
        CheckHr(_writer.Finalize(), "IMFSinkWriter.Finalize");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_writer != null)
        {
            if (!_finalized && FramesWritten > 0)
            {
                try { _writer.Finalize(); } catch { }
            }
            Marshal.ReleaseComObject(_writer);
            _writer = null;
        }

        if (_mfStarted)
        {
            _mfStarted = false;
            try { MFShutdown(); } catch { }
        }
    }

    private static ulong Pack(uint hi, uint lo) => ((ulong)hi << 32) | lo;

    private static void CheckHr(int hr, string operation)
    {
        if (hr < 0)
            throw new COMException($"MediaFoundation {operation} failed (HRESULT 0x{hr:X8}).", hr);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")]
    private interface IMFAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
        void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
        void SetDouble();
        [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore();
        void GetCount(); void GetItemByIndex(); void CopyAllItems();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
    private interface IMFMediaType : IMFAttributes
    {
        new void GetItem(); new void GetItemType(); new void CompareItem(); new void Compare();
        new void GetUINT32(); new void GetUINT64(); new void GetDouble(); new void GetGUID();
        new void GetStringLength(); new void GetString(); new void GetAllocatedString();
        new void GetBlobSize(); new void GetBlob(); new void GetAllocatedBlob(); new void GetUnknown();
        new void SetItem(); new void DeleteItem(); new void DeleteAllItems();
        [PreserveSig] new int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In] ref Guid guidKey, ulong unValue);
        new void SetDouble();
        [PreserveSig] new int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        new void SetString(); new void SetBlob(); new void SetUnknown(); new void LockStore(); new void UnlockStore();
        new void GetCount(); new void GetItemByIndex(); new void CopyAllItems();
        void GetMajorType(); void IsCompressedFormat(); void IsEqual(); void GetRepresentation(); void FreeRepresentation();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("045FA593-8799-42b8-BC8D-8968C6453507")]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
        [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
        [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
    private interface IMFSample : IMFAttributes
    {
        new void GetItem(); new void GetItemType(); new void CompareItem(); new void Compare();
        new void GetUINT32(); new void GetUINT64(); new void GetDouble(); new void GetGUID();
        new void GetStringLength(); new void GetString(); new void GetAllocatedString();
        new void GetBlobSize(); new void GetBlob(); new void GetAllocatedBlob(); new void GetUnknown();
        new void SetItem(); new void DeleteItem(); new void DeleteAllItems();
        [PreserveSig] new int SetUINT32([In] ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64([In] ref Guid guidKey, ulong unValue);
        new void SetDouble();
        [PreserveSig] new int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
        new void SetString(); new void SetBlob(); new void SetUnknown(); new void LockStore(); new void UnlockStore();
        new void GetCount(); new void GetItemByIndex(); new void CopyAllItems();
        [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
        [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
        [PreserveSig] int GetSampleTime(out long phnsSampleTime);
        [PreserveSig] int SetSampleTime(long hnsSampleTime);
        [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
        [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
        [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
        [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
        [PreserveSig] int AddBuffer(IMFMediaBuffer pBuffer);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d")]
    private interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IMFMediaType pTargetMediaType, out uint pdwStreamIndex);
        [PreserveSig] int SetInputMediaType(uint dwStreamIndex, IMFMediaType pInputMediaType, IMFAttributes? pEncodingParameters);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(uint dwStreamIndex, IMFSample pSample);
        [PreserveSig] int SendStreamTick(uint dwStreamIndex, long llTimestamp);
        [PreserveSig] int PlaceMarker();
        [PreserveSig] int NotifyEndOfSegment(uint dwStreamIndex);
        [PreserveSig] int Flush(uint dwStreamIndex);
        [PreserveSig] int Finalize();
    }

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint dwFlags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IMFMediaType ppMFType);
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IMFMediaBuffer ppBuffer);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IMFSample ppSample);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string pwszOutputURL, IntPtr pByteStream, IMFAttributes? pAttributes, out IMFSinkWriter ppSinkWriter);
}
