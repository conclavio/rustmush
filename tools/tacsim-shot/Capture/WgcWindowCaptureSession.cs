using System.Runtime.InteropServices;
using TacSimShot.Models;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace TacSimShot.Capture;

/// <summary>
/// GPU-accelerated window capture session built on Windows.Graphics.Capture (WGC) and
/// Direct3D 11 staging subresource copies. Captures DirectX / Unity windows directly from
/// the DWM compositor at 30–60 FPS with zero external dependencies, copying only the
/// requested client-area or cropped-region pixels from GPU to CPU.
/// </summary>
internal sealed unsafe class WgcWindowCaptureSession : IDisposable
{
    private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D_DRIVER_TYPE_WARP = 5;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_SDK_VERSION = 7;
    private const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    private const uint D3D11_USAGE_STAGING = 3;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000;
    private const uint D3D11_MAP_READ = 1;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    private static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid IID_ID3D11Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");
    private static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid IID_IGraphicsCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IID_IGraphicsCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
    private static readonly Guid IID_IGraphicsCaptureSession3 = new("f2cdd966-22ae-5ea1-9596-3a289344c3be");

    private readonly IntPtr _hwnd;
    private readonly object _frameLock = new();
    private readonly ManualResetEventSlim _frameReady = new(false);

    private IntPtr _d3dDevice;
    private IntPtr _d3dContext;
    private IntPtr _stagingTex;
    private int _stagingWidth;
    private int _stagingHeight;

    private IDirect3DDevice? _winrtDevice;
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _framePool;
    private GraphicsCaptureSession? _session;
    private SizeInt32 _poolSize;

    private Direct3D11CaptureFrame? _pendingFrame;
    private volatile bool _closed;
    private bool _disposed;

    public bool IsWindowClosed => _closed;

    private WgcWindowCaptureSession(IntPtr hwnd)
    {
        _hwnd = hwnd;

        if (!GraphicsCaptureSession.IsSupported())
            throw new PlatformNotSupportedException("Windows.Graphics.Capture is not supported on this system.");

        try
        {
            CreateD3D11Device(out _d3dDevice, out _d3dContext, out _winrtDevice);
            _item = CreateCaptureItemForWindow(hwnd);
            _poolSize = _item.Size;
            if (_poolSize.Width <= 0 || _poolSize.Height <= 0)
                throw new InvalidOperationException($"WGC returned empty capture size ({_poolSize.Width}x{_poolSize.Height}).");

            _item.Closed += OnItemClosed;

            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _winrtDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                _poolSize);
            _framePool.FrameArrived += OnFrameArrived;

            _session = _framePool.CreateCaptureSession(_item);
            TryDisableYellowBorder(_session);
            _session.StartCapture();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static WgcWindowCaptureSession? TryCreate(IntPtr hwnd, out string? error)
    {
        error = null;
        try
        {
            return new WgcWindowCaptureSession(hwnd);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        _closed = true;
        lock (_frameLock)
        {
            if (_disposed) return;
            _frameReady.Set();
        }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        Direct3D11CaptureFrame? frame;
        try
        {
            frame = sender.TryGetNextFrame();
        }
        catch
        {
            return;
        }

        if (frame == null) return;

        lock (_frameLock)
        {
            if (_disposed)
            {
                frame.Dispose();
                return;
            }
            _pendingFrame?.Dispose();
            _pendingFrame = frame;
            _frameReady.Set();
        }
    }

    /// <summary>
    /// Copies the latest WGC compositor frame into <paramref name="destinationBgra"/> (top-down BGRA32,
    /// stride = <paramref name="targetWidth"/> * 4), cropping cleanly to the window's client area and
    /// optional <paramref name="region"/> on the GPU before CPU readback.
    /// Returns false if no new frame arrived within <paramref name="waitTimeoutMs"/>.
    /// </summary>
    public bool TryCopyLatestFrameBgra(
        int targetWidth,
        int targetHeight,
        CaptureRegion? region,
        byte[] destinationBgra,
        int waitTimeoutMs)
    {
        if (_disposed || _closed)
            return false;

        Direct3D11CaptureFrame? frame = TakePendingFrame();
        if (frame == null && waitTimeoutMs > 0)
        {
            _frameReady.Wait(waitTimeoutMs);
            frame = TakePendingFrame();
        }

        if (frame == null)
            return false;

        using (frame)
        {
            SizeInt32 contentSize = frame.ContentSize;
            if (contentSize.Width <= 0 || contentSize.Height <= 0)
                return false;

            if (contentSize.Width != _poolSize.Width || contentSize.Height != _poolSize.Height)
            {
                _poolSize = contentSize;
                try
                {
                    _framePool?.Recreate(
                        _winrtDevice!,
                        DirectXPixelFormat.B8G8R8A8UIntNormalized,
                        2,
                        contentSize);
                }
                catch { }
            }

            IntPtr srcTex = GetD3D11TextureFromSurface(frame.Surface);
            if (srcTex == IntPtr.Zero)
                return false;

            try
            {
                D3D11_TEXTURE2D_DESC desc;
                ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, void>)(*(IntPtr**)srcTex)[10])(srcTex, &desc);

                int texW = Math.Min((int)desc.Width, contentSize.Width);
                int texH = Math.Min((int)desc.Height, contentSize.Height);
                if (texW <= 0 || texH <= 0)
                    return false;

                if (!TryComputeClientBounds(texW, texH, out int offsetX, out int offsetY, out int clientW, out int clientH))
                    return false;

                PixelRect crop = region != null
                    ? region.ResolveForClient(clientW, clientH, evenAlign: true)
                    : new PixelRect { X = 0, Y = 0, Width = Math.Min(targetWidth, clientW), Height = Math.Min(targetHeight, clientH) };

                int srcLeft = Math.Clamp(offsetX + crop.X, 0, Math.Max(0, texW - 1));
                int srcTop = Math.Clamp(offsetY + crop.Y, 0, Math.Max(0, texH - 1));
                int copyW = Math.Clamp(Math.Min(crop.Width, targetWidth), 1, Math.Max(1, texW - srcLeft));
                int copyH = Math.Clamp(Math.Min(crop.Height, targetHeight), 1, Math.Max(1, texH - srcTop));

                EnsureStagingTexture(targetWidth, targetHeight);

                var srcBox = new D3D11_BOX
                {
                    Left = (uint)srcLeft,
                    Top = (uint)srcTop,
                    Front = 0,
                    Right = (uint)(srcLeft + copyW),
                    Bottom = (uint)(srcTop + copyH),
                    Back = 1
                };

                // ID3D11DeviceContext::CopySubresourceRegion [slot 46]
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, D3D11_BOX*, void>)(*(IntPtr**)_d3dContext)[46])(
                    _d3dContext, _stagingTex, 0, 0, 0, 0, srcTex, 0, &srcBox);

                // ID3D11DeviceContext::Map [slot 14]
                D3D11_MAPPED_SUBRESOURCE mapped;
                int mapHr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)(*(IntPtr**)_d3dContext)[14])(
                    _d3dContext, _stagingTex, 0, D3D11_MAP_READ, 0, &mapped);
                if (mapHr < 0)
                    return false;

                try
                {
                    int dstRowBytes = targetWidth * 4;
                    int copyRowBytes = copyW * 4;

                    if (copyW != targetWidth || copyH != targetHeight)
                        Array.Clear(destinationBgra, 0, dstRowBytes * targetHeight);

                    fixed (byte* dstBase = destinationBgra)
                    {
                        byte* srcBase = (byte*)mapped.pData;
                        if (copyW == targetWidth && mapped.RowPitch == (uint)dstRowBytes)
                        {
                            long totalBytes = (long)dstRowBytes * copyH;
                            Buffer.MemoryCopy(srcBase, dstBase, totalBytes, totalBytes);
                        }
                        else
                        {
                            for (int y = 0; y < copyH; y++)
                            {
                                Buffer.MemoryCopy(
                                    srcBase + (long)y * mapped.RowPitch,
                                    dstBase + (long)y * dstRowBytes,
                                    copyRowBytes,
                                    copyRowBytes);
                            }
                        }
                    }
                    return true;
                }
                finally
                {
                    // ID3D11DeviceContext::Unmap [slot 15]
                    ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)(*(IntPtr**)_d3dContext)[15])(_d3dContext, _stagingTex, 0);
                }
            }
            finally
            {
                Marshal.Release(srcTex);
            }
        }
    }

    private Direct3D11CaptureFrame? TakePendingFrame()
    {
        lock (_frameLock)
        {
            var f = _pendingFrame;
            _pendingFrame = null;
            _frameReady.Reset();
            return f;
        }
    }

    private bool TryComputeClientBounds(int texW, int texH, out int offsetX, out int offsetY, out int clientW, out int clientH)
    {
        offsetX = 0;
        offsetY = 0;
        clientW = texW;
        clientH = texH;

        if (!IsWindow(_hwnd) || IsIconic(_hwnd))
            return false;
        if (!GetClientRect(_hwnd, out RECT cr))
            return false;

        int cw = cr.Right - cr.Left;
        int ch = cr.Bottom - cr.Top;
        if (cw < 2 || ch < 2)
            return false;

        // Borderless fullscreen or frameless window: texture already matches client area 1:1
        if (cw == texW && ch == texH)
        {
            clientW = cw;
            clientH = ch;
            return true;
        }

        POINT clientOrigin = new() { X = 0, Y = 0 };
        ClientToScreen(_hwnd, ref clientOrigin);

        // WGC captures DWMWA_EXTENDED_FRAME_BOUNDS (excludes invisible Win10/11 drop-shadow border)
        RECT frameRect;
        if (DwmGetWindowAttribute(_hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out frameRect, Marshal.SizeOf<RECT>()) != 0)
        {
            if (!GetWindowRect(_hwnd, out frameRect))
                return false;
        }

        int rawOffX = clientOrigin.X - frameRect.Left;
        int rawOffY = clientOrigin.Y - frameRect.Top;
        if (rawOffX >= texW || rawOffY >= texH)
            return false;

        offsetX = Math.Clamp(rawOffX, 0, Math.Max(0, texW - 1));
        offsetY = Math.Clamp(rawOffY, 0, Math.Max(0, texH - 1));
        clientW = Math.Min(cw, texW - offsetX);
        clientH = Math.Min(ch, texH - offsetY);
        return clientW >= 2 && clientH >= 2;
    }

    private void EnsureStagingTexture(int width, int height)
    {
        if (_stagingTex != IntPtr.Zero && _stagingWidth == width && _stagingHeight == height)
            return;

        if (_stagingTex != IntPtr.Zero)
        {
            Marshal.Release(_stagingTex);
            _stagingTex = IntPtr.Zero;
        }

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDescCount = 1,
            SampleDescQuality = 0,
            Usage = D3D11_USAGE_STAGING,
            BindFlags = 0,
            CPUAccessFlags = D3D11_CPU_ACCESS_READ,
            MiscFlags = 0
        };

        // ID3D11Device::CreateTexture2D [slot 5]
        IntPtr tex;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)(*(IntPtr**)_d3dDevice)[5])(
            _d3dDevice, &desc, IntPtr.Zero, &tex);
        if (hr < 0 || tex == IntPtr.Zero)
            throw new COMException($"ID3D11Device::CreateTexture2D staging ({width}x{height}) failed (0x{hr:X8}).", hr);

        _stagingTex = tex;
        _stagingWidth = width;
        _stagingHeight = height;
    }

    private static void CreateD3D11Device(out IntPtr d3dDevice, out IntPtr d3dContext, out IDirect3DDevice winrtDevice)
    {
        int hr = D3D11CreateDevice(
            IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION,
            out d3dDevice, out _, out d3dContext);

        if (hr < 0 || d3dDevice == IntPtr.Zero)
        {
            hr = D3D11CreateDevice(
                IntPtr.Zero, D3D_DRIVER_TYPE_WARP, IntPtr.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT, IntPtr.Zero, 0, D3D11_SDK_VERSION,
                out d3dDevice, out _, out d3dContext);
        }

        if (hr < 0 || d3dDevice == IntPtr.Zero || d3dContext == IntPtr.Zero)
            throw new COMException($"D3D11CreateDevice failed (0x{hr:X8}).", hr);

        // Enable multithread protection because WGC's internal copy thread shares this D3D11 device
        Guid mtIid = IID_ID3D11Multithread;
        if (Marshal.QueryInterface(d3dContext, in mtIid, out IntPtr mtPtr) == 0 && mtPtr != IntPtr.Zero)
        {
            try
            {
                // ID3D11Multithread::SetMultithreadProtected [slot 5]
                ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)(*(IntPtr**)mtPtr)[5])(mtPtr, 1);
            }
            finally
            {
                Marshal.Release(mtPtr);
            }
        }

        Guid dxgiIid = IID_IDXGIDevice;
        int qiHr = Marshal.QueryInterface(d3dDevice, in dxgiIid, out IntPtr dxgiDevice);
        if (qiHr < 0 || dxgiDevice == IntPtr.Zero)
            throw new COMException($"QueryInterface(IDXGIDevice) failed (0x{qiHr:X8}).", qiHr);

        IntPtr graphicsDeviceAbi = IntPtr.Zero;
        try
        {
            int wrapHr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out graphicsDeviceAbi);
            if (wrapHr < 0 || graphicsDeviceAbi == IntPtr.Zero)
                throw new COMException($"CreateDirect3D11DeviceFromDXGIDevice failed (0x{wrapHr:X8}).", wrapHr);

            winrtDevice = WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(graphicsDeviceAbi);
        }
        finally
        {
            if (graphicsDeviceAbi != IntPtr.Zero) Marshal.Release(graphicsDeviceAbi);
            Marshal.Release(dxgiDevice);
        }
    }

    private static GraphicsCaptureItem CreateCaptureItemForWindow(IntPtr hwnd)
    {
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        IntPtr hstring = IntPtr.Zero;
        IntPtr factoryPtr = IntPtr.Zero;
        IntPtr itemPtr = IntPtr.Zero;

        try
        {
            int hsHr = WindowsCreateString(className, (uint)className.Length, out hstring);
            if (hsHr < 0)
                throw new COMException($"WindowsCreateString failed (0x{hsHr:X8}).", hsHr);

            Guid interopIid = IID_IGraphicsCaptureItemInterop;
            int facHr = RoGetActivationFactory(hstring, in interopIid, out factoryPtr);
            if (facHr < 0 || factoryPtr == IntPtr.Zero)
                throw new COMException($"RoGetActivationFactory(IGraphicsCaptureItemInterop) failed (0x{facHr:X8}).", facHr);

            Guid itemIid = IID_IGraphicsCaptureItem;
            // IGraphicsCaptureItemInterop::CreateForWindow [slot 3]
            int createHr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)factoryPtr)[3])(
                factoryPtr, hwnd, &itemIid, &itemPtr);
            if (createHr < 0 || itemPtr == IntPtr.Zero)
                throw new COMException($"CreateForWindow failed (0x{createHr:X8}).", createHr);

            return WinRT.MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr);
        }
        finally
        {
            if (itemPtr != IntPtr.Zero) Marshal.Release(itemPtr);
            if (factoryPtr != IntPtr.Zero) Marshal.Release(factoryPtr);
            if (hstring != IntPtr.Zero) WindowsDeleteString(hstring);
        }
    }

    private static IntPtr GetD3D11TextureFromSurface(IDirect3DSurface surface)
    {
        IntPtr surfaceAbi = WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        if (surfaceAbi == IntPtr.Zero)
            return IntPtr.Zero;

        IntPtr accessPtr = IntPtr.Zero;
        try
        {
            Guid accessIid = IID_IDirect3DDxgiInterfaceAccess;
            if (Marshal.QueryInterface(surfaceAbi, in accessIid, out accessPtr) != 0 || accessPtr == IntPtr.Zero)
                return IntPtr.Zero;

            Guid texIid = IID_ID3D11Texture2D;
            IntPtr texPtr = IntPtr.Zero;
            // IDirect3DDxgiInterfaceAccess::GetInterface [slot 3]
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(IntPtr**)accessPtr)[3])(
                accessPtr, &texIid, &texPtr);
            return hr >= 0 ? texPtr : IntPtr.Zero;
        }
        finally
        {
            if (accessPtr != IntPtr.Zero) Marshal.Release(accessPtr);
            Marshal.Release(surfaceAbi);
        }
    }

    private static void TryDisableYellowBorder(GraphicsCaptureSession session)
    {
        IntPtr sessionAbi = IntPtr.Zero;
        IntPtr session3Ptr = IntPtr.Zero;
        try
        {
            sessionAbi = WinRT.MarshalInspectable<GraphicsCaptureSession>.FromManaged(session);
            if (sessionAbi == IntPtr.Zero) return;

            Guid s3Iid = IID_IGraphicsCaptureSession3;
            if (Marshal.QueryInterface(sessionAbi, in s3Iid, out session3Ptr) == 0 && session3Ptr != IntPtr.Zero)
            {
                // IGraphicsCaptureSession3::put_IsBorderRequired [slot 7]
                _ = ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)(*(IntPtr**)session3Ptr)[7])(session3Ptr, 0);
            }
        }
        catch
        {
            // Optional on Windows 10 < 2104; ignore gracefully
        }
        finally
        {
            if (session3Ptr != IntPtr.Zero) Marshal.Release(session3Ptr);
            if (sessionAbi != IntPtr.Zero) Marshal.Release(sessionAbi);
        }
    }

    public void Dispose()
    {
        lock (_frameLock)
        {
            if (_disposed) return;
            _disposed = true;
            _pendingFrame?.Dispose();
            _pendingFrame = null;
        }

        if (_item != null)
        {
            try { _item.Closed -= OnItemClosed; } catch { }
            _item = null;
        }

        if (_framePool != null)
        {
            try { _framePool.FrameArrived -= OnFrameArrived; } catch { }
        }

        try { _session?.Dispose(); } catch { }
        _session = null;

        try { _framePool?.Dispose(); } catch { }
        _framePool = null;

        try { _winrtDevice?.Dispose(); } catch { }
        _winrtDevice = null;

        if (_stagingTex != IntPtr.Zero) { Marshal.Release(_stagingTex); _stagingTex = IntPtr.Zero; }
        if (_d3dContext != IntPtr.Zero) { Marshal.Release(_d3dContext); _d3dContext = IntPtr.Zero; }
        if (_d3dDevice != IntPtr.Zero) { Marshal.Release(_d3dDevice); _d3dDevice = IntPtr.Zero; }

        _frameReady.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_BOX
    {
        public uint Left, Top, Front, Right, Bottom, Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public IntPtr pData;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleDescCount;
        public uint SampleDescQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        uint driverType,
        IntPtr software,
        uint flags,
        IntPtr pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        out uint pFeatureLevel,
        out IntPtr ppImmediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, uint length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
}
