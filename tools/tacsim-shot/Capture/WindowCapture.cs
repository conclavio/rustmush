using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using TacSimShot.Models;

namespace TacSimShot.Capture;

public enum ManualCaptureSource
{
    Unity,
    W11Term,
    Edge,
    Auto
}

public sealed record EdgeViewportHint(
    double ScreenX,
    double ScreenY,
    double InnerWidth,
    double InnerHeight,
    double OuterWidth,
    double OuterHeight,
    double DevicePixelRatio);

public sealed class WindowCaptureResult : IDisposable
{
    public required Bitmap Bitmap { get; init; }
    public required WindowCaptureInfo Info { get; init; }
    public required long ElapsedMs { get; init; }

    /// <summary>What is not as usual about the picture, or null.</summary>
    public string? Warning { get; init; }

    /// <summary>Resolved client-space region if a subsection crop was applied; null for full client area.</summary>
    public CaptureRegion? AppliedRegion { get; init; }

    public void Dispose() => Bitmap.Dispose();
}

public sealed record WindowClientGeometry(
    int ScreenX,
    int ScreenY,
    int ClientWidth,
    int ClientHeight,
    int WindowLeft,
    int WindowTop,
    int WindowWidth,
    int WindowHeight,
    int ClientOffsetX,
    int ClientOffsetY,
    uint Dpi);

public static class WindowCapture
{
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;
    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    private static int _dpiInitialized;

    public static void EnsurePerMonitorDpiAwareness()
    {
        if (Interlocked.Exchange(ref _dpiInitialized, 1) == 0)
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                // Ignore if DPI awareness was already set by application manifest / host.
            }
        }
    }

    public sealed record FoundTacSimWindow(
        IntPtr Handle,
        int ProcessId,
        string ProcessName,
        string WindowTitle,
        string WindowClass,
        string? ExecutablePath);

    private const string ToolProcessName = "tacsim-shot";
    private const string UnityWindowClass = "UnityWndClass";
    private const string W11TermProcessName = "w11term";
    private const string EdgeProcessName = "msedge";

    public static ManualCaptureSource ParseManualCaptureSource(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "w11term" or "terminal" => ManualCaptureSource.W11Term,
            "edge" or "web" => ManualCaptureSource.Edge,
            "auto" => ManualCaptureSource.Auto,
            _ => ManualCaptureSource.Unity
        };

    /// <summary>
    /// The game is the process with the configured name, or a Unity window with the configured title
    /// (a renamed build). The title alone does not count: a browser tab or an editor can have it too.
    /// This tool is never the game, although its name has "TacSim" in it.
    /// </summary>
    public static bool IsGame(int processId, string processName, string windowTitle, string windowClass, string processNameFilter, string titleFilter) =>
        !IsThisTool(processId, processName) &&
        (IsGameProcess(processName, processNameFilter) || IsUnityWindowWithTitle(windowTitle, windowClass, titleFilter));

    private static bool IsUnityWindowWithTitle(string windowTitle, string windowClass, string titleFilter) =>
        windowClass.Equals(UnityWindowClass, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrEmpty(titleFilter) && windowTitle.Contains(titleFilter, StringComparison.OrdinalIgnoreCase);

    private static bool IsThisTool(int processId, string processName) =>
        processId == Environment.ProcessId || processName.Equals(ToolProcessName, StringComparison.OrdinalIgnoreCase);

    private static bool IsGameProcess(string processName, string filter)
    {
        filter = filter.Trim();
        if (filter.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) filter = filter[..^4];
        return processName.Equals(filter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True while the game or a window of this process is in front.</summary>
    public static bool IsGameOrThisToolInFront(string processNameFilter, string titleFilter) =>
        IsTargetOrThisToolInFront(ManualCaptureSource.Unity, processNameFilter, titleFilter);

    /// <summary>
    /// True while the configured manual capture target (Unity, w11term, Microsoft Edge, or any of them in Auto mode)
    /// or this Studio process is in front.
    /// </summary>
    public static bool IsTargetOrThisToolInFront(ManualCaptureSource source, string processNameFilter, string titleFilter)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == Environment.ProcessId) return true;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            string pname = p.ProcessName;
            if (IsThisTool((int)pid, pname)) return true;

            bool isUnity = IsGame((int)pid, pname, GetWindowTextString(hwnd), GetClassNameString(hwnd), processNameFilter, titleFilter);
            bool isTerm = pname.Equals(W11TermProcessName, StringComparison.OrdinalIgnoreCase);
            bool isEdge = pname.Equals(EdgeProcessName, StringComparison.OrdinalIgnoreCase);

            return source switch
            {
                ManualCaptureSource.Unity => isUnity,
                ManualCaptureSource.W11Term => isTerm,
                ManualCaptureSource.Edge => isEdge,
                ManualCaptureSource.Auto => isUnity || isTerm || isEdge,
                _ => isUnity
            };
        }
        catch
        {
            return false; // The process ended meanwhile
        }
    }

    /// <summary>Returns which capture target is currently in the foreground, or null if another app (or Studio itself) is focused.</summary>
    public static ManualCaptureSource? DetectForegroundSource(string processNameFilter, string titleFilter)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == Environment.ProcessId) return null;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            string pname = p.ProcessName;
            if (IsThisTool((int)pid, pname)) return null;
            if (pname.Equals(W11TermProcessName, StringComparison.OrdinalIgnoreCase)) return ManualCaptureSource.W11Term;
            if (pname.Equals(EdgeProcessName, StringComparison.OrdinalIgnoreCase)) return ManualCaptureSource.Edge;
            if (IsGame((int)pid, pname, GetWindowTextString(hwnd), GetClassNameString(hwnd), processNameFilter, titleFilter))
                return ManualCaptureSource.Unity;
            return null;
        }
        catch
        {
            return null;
        }
    }

    public static FoundTacSimWindow? FindEdgeWindow(string? titleHint = null) =>
        FindWindowByProcessName(EdgeProcessName, preferredClass: "Chrome_WidgetWin_1", titleHint: titleHint);

    public static FoundTacSimWindow? FindW11TermWindow() =>
        FindWindowByProcessName(W11TermProcessName, preferredClass: null, titleHint: null);

    public static FoundTacSimWindow? FindTargetWindow(ManualCaptureSource source, string processNameFilter, string titleFilter, string? edgeTitleHint = null) =>
        source switch
        {
            ManualCaptureSource.W11Term => FindW11TermWindow(),
            ManualCaptureSource.Edge => FindEdgeWindow(edgeTitleHint),
            ManualCaptureSource.Auto =>
                DetectForegroundSource(processNameFilter, titleFilter) switch
                {
                    ManualCaptureSource.W11Term => FindW11TermWindow(),
                    ManualCaptureSource.Edge => FindEdgeWindow(edgeTitleHint),
                    ManualCaptureSource.Unity => FindTacSimWindow(processNameFilter, titleFilter),
                    _ => FindTacSimWindow(processNameFilter, titleFilter)
                        ?? FindW11TermWindow()
                        ?? FindEdgeWindow(edgeTitleHint)
                },
            _ => FindTacSimWindow(processNameFilter, titleFilter)
        };

    private static FoundTacSimWindow? FindWindowByProcessName(string targetProcessName, string? preferredClass, string? titleHint)
    {
        EnsurePerMonitorDpiAwareness();
        IntPtr fgHwnd = GetForegroundWindow();
        var matchingPids = new HashSet<int>();

        foreach (var proc in Process.GetProcessesByName(targetProcessName))
        {
            try
            {
                if (!IsThisTool(proc.Id, proc.ProcessName))
                    matchingPids.Add(proc.Id);
            }
            catch { }
            finally { proc.Dispose(); }
        }

        if (matchingPids.Count == 0)
            return null;

        var candidates = new List<(FoundTacSimWindow win, int score, long area)>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (!matchingPids.Contains((int)pid))
                return true;

            if (!GetClientRect(hwnd, out RECT cr))
                return true;

            int cw = cr.Right - cr.Left;
            int ch = cr.Bottom - cr.Top;
            if (cw < 120 || ch < 80)
                return true;

            string title = GetWindowTextString(hwnd);
            string cls = GetClassNameString(hwnd);
            long area = (long)cw * ch;

            int score = 100;
            if (!string.IsNullOrEmpty(preferredClass) && cls.Equals(preferredClass, StringComparison.OrdinalIgnoreCase))
                score += 40;
            if (!string.IsNullOrWhiteSpace(titleHint) && title.Contains(titleHint, StringComparison.OrdinalIgnoreCase))
                score += 80;
            if (hwnd == fgHwnd)
                score += 30;
            if (!string.IsNullOrWhiteSpace(title))
                score += 10;

            string? exePath = null;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                try { exePath = p.MainModule?.FileName; } catch { }
            }
            catch { }

            candidates.Add((new FoundTacSimWindow(hwnd, (int)pid, targetProcessName, title, cls, exePath), score, area));
            return true;
        }, IntPtr.Zero);

        return candidates
            .OrderByDescending(c => c.score)
            .ThenByDescending(c => c.area)
            .Select(c => c.win)
            .FirstOrDefault();
    }

    /// <summary>
    /// Captures a Microsoft Edge window at native DPI. When <paramref name="viewport"/> is provided
    /// by the bookmarklet, strips the top browser chrome (tabs / address / favorites bar) so the
    /// output contains only the clean web viewport, then optionally crops to <paramref name="region"/>.
    /// </summary>
    public static WindowCaptureResult CaptureEdgeWindow(
        FoundTacSimWindow edgeTarget,
        CaptureRegion? region = null,
        EdgeViewportHint? viewport = null)
    {
        var baseCap = CaptureClientArea(edgeTarget, region: null);
        Bitmap working = baseCap.Bitmap;
        bool strippedChrome = false;

        try
        {
            if (viewport != null &&
                viewport.InnerWidth >= 64 &&
                viewport.InnerHeight >= 64 &&
                viewport.DevicePixelRatio > 0.25 &&
                viewport.DevicePixelRatio <= 4.0)
            {
                int vpW = (int)Math.Round(viewport.InnerWidth * viewport.DevicePixelRatio);
                int vpH = (int)Math.Round(viewport.InnerHeight * viewport.DevicePixelRatio);
                int topChrome = working.Height - vpH;

                if (vpW <= working.Width + 8 &&
                    vpH <= working.Height + 8 &&
                    topChrome >= 0 &&
                    topChrome < working.Height / 2)
                {
                    int cropW = Math.Clamp(vpW, 64, working.Width);
                    int cropH = Math.Clamp(vpH, 64, working.Height - topChrome);
                    var vpBmp = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(vpBmp))
                    {
                        g.DrawImage(
                            working,
                            new Rectangle(0, 0, cropW, cropH),
                            new Rectangle(0, topChrome, cropW, cropH),
                            GraphicsUnit.Pixel);
                    }
                    working.Dispose();
                    working = vpBmp;
                    strippedChrome = true;
                }
            }

            CaptureRegion? appliedRegion = null;
            if (region != null)
            {
                var r = region.ResolveForClient(working.Width, working.Height, evenAlign: false);
                var cropped = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(cropped))
                    g.DrawImage(working, new Rectangle(0, 0, r.Width, r.Height), new Rectangle(r.X, r.Y, r.Width, r.Height), GraphicsUnit.Pixel);
                appliedRegion = CaptureRegion.FromClientRect(r.X, r.Y, r.Width, r.Height, working.Width, working.Height);
                working.Dispose();
                working = cropped;
            }

            return new WindowCaptureResult
            {
                Bitmap = working,
                ElapsedMs = baseCap.ElapsedMs,
                Warning = baseCap.Warning,
                AppliedRegion = appliedRegion,
                Info = new WindowCaptureInfo
                {
                    ProcessId = baseCap.Info.ProcessId,
                    ProcessName = baseCap.Info.ProcessName,
                    WindowTitle = baseCap.Info.WindowTitle,
                    WindowClass = baseCap.Info.WindowClass,
                    Width = working.Width,
                    Height = working.Height,
                    Dpi = baseCap.Info.Dpi,
                    CaptureMethod = strippedChrome
                        ? $"{baseCap.Info.CaptureMethod} (Edge Viewport)"
                        : $"{baseCap.Info.CaptureMethod} (Edge Client)",
                    ExecutablePath = baseCap.Info.ExecutablePath
                }
            };
        }
        catch
        {
            working.Dispose();
            throw;
        }
    }

    public static FoundTacSimWindow? FindTacSimWindow(string processNameFilter = "RustMUSH_TacSim", string titleFilter = "TacSim 3D")
    {
        EnsurePerMonitorDpiAwareness();

        var candidates = new List<(FoundTacSimWindow win, int score, long area)>();
        var matchingPids = new HashSet<int>();
        var toolPids = new HashSet<int>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (IsThisTool(proc.Id, proc.ProcessName))
                    toolPids.Add(proc.Id);
                else if (IsGameProcess(proc.ProcessName, processNameFilter))
                    matchingPids.Add(proc.Id);
            }
            catch
            {
                // Access denied on protected system processes
            }
            finally
            {
                proc.Dispose();
            }
        }

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (toolPids.Contains((int)pid))
                return true;
            string title = GetWindowTextString(hwnd);
            string cls = GetClassNameString(hwnd);

            bool pidMatch = matchingPids.Contains((int)pid);
            bool titleMatch = IsUnityWindowWithTitle(title, cls, titleFilter);

            if (!pidMatch && !titleMatch)
                return true;

            if (!GetClientRect(hwnd, out RECT cr))
                return true;

            long area = (long)Math.Max(0, cr.Right - cr.Left) * Math.Max(0, cr.Bottom - cr.Top);
            int score = 0;
            if (pidMatch) score += 100;
            if (cls.Equals(UnityWindowClass, StringComparison.OrdinalIgnoreCase)) score += 50;
            if (titleMatch) score += 30;
            if (area > 0) score += 20;

            string procName = processNameFilter;
            string? exePath = null;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                procName = p.ProcessName;
                try { exePath = p.MainModule?.FileName; } catch { }
            }
            catch
            {
                // Ignore race if process exited
            }

            candidates.Add((new FoundTacSimWindow(hwnd, (int)pid, procName, title, cls, exePath), score, area));
            return true;
        }, IntPtr.Zero);

        if (candidates.Count == 0)
            return null;

        return candidates
            .OrderByDescending(c => c.score)
            .ThenByDescending(c => c.area)
            .First()
            .win;
    }

    public static WindowClientGeometry GetClientGeometry(FoundTacSimWindow target)
    {
        EnsurePerMonitorDpiAwareness();

        if (!IsWindow(target.Handle))
            throw new InvalidOperationException("TacSim window handle is no longer valid.");
        if (IsIconic(target.Handle))
            throw new InvalidOperationException("TacSim 3D window is minimized. Restore the game window before capturing.");

        if (!GetWindowRect(target.Handle, out RECT wr))
            throw new InvalidOperationException($"GetWindowRect failed (Win32 error {Marshal.GetLastWin32Error()}).");
        if (!GetClientRect(target.Handle, out RECT cr))
            throw new InvalidOperationException($"GetClientRect failed (Win32 error {Marshal.GetLastWin32Error()}).");

        int cw = cr.Right - cr.Left;
        int ch = cr.Bottom - cr.Top;
        int ww = wr.Right - wr.Left;
        int wh = wr.Bottom - wr.Top;

        if (cw <= 0 || ch <= 0 || ww <= 0 || wh <= 0)
            throw new InvalidOperationException($"TacSim window has non-positive dimensions (window={ww}x{wh}, client={cw}x{ch}).");

        POINT clientOrigin = new() { X = 0, Y = 0 };
        ClientToScreen(target.Handle, ref clientOrigin);
        int ox = Math.Clamp(clientOrigin.X - wr.Left, 0, Math.Max(0, ww - 1));
        int oy = Math.Clamp(clientOrigin.Y - wr.Top, 0, Math.Max(0, wh - 1));
        int cropW = Math.Min(cw, ww - ox);
        int cropH = Math.Min(ch, wh - oy);

        uint dpi = 96;
        try { dpi = GetDpiForWindow(target.Handle); } catch { }

        return new WindowClientGeometry(
            ScreenX: clientOrigin.X,
            ScreenY: clientOrigin.Y,
            ClientWidth: cropW,
            ClientHeight: cropH,
            WindowLeft: wr.Left,
            WindowTop: wr.Top,
            WindowWidth: ww,
            WindowHeight: wh,
            ClientOffsetX: ox,
            ClientOffsetY: oy,
            Dpi: dpi);
    }

    public static WindowCaptureResult CaptureClientArea(FoundTacSimWindow target, CaptureRegion? region = null)
    {
        EnsurePerMonitorDpiAwareness();
        var sw = Stopwatch.StartNew();
        var geom = GetClientGeometry(target);

        string method = "PrintWindow";
        string? warning = null;
        Bitmap? clientBmp = TryCaptureWithPrintWindow(
            target.Handle, geom.WindowWidth, geom.WindowHeight,
            geom.ClientOffsetX, geom.ClientOffsetY, geom.ClientWidth, geom.ClientHeight);

        if (clientBmp == null || IsNearlyAllBlack(clientBmp))
        {
            (clientBmp, method, warning) = ChooseFallback(
                clientBmp,
                gameInFront: GetForegroundWindow() == target.Handle,
                () => CaptureFromScreenDc(geom.ScreenX, geom.ScreenY, geom.ClientWidth, geom.ClientHeight));
        }

        CaptureRegion? appliedRegion = null;
        if (region != null)
        {
            var r = region.ResolveForClient(clientBmp.Width, clientBmp.Height, evenAlign: false);
            var cropped = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(cropped))
            {
                g.DrawImage(clientBmp, new Rectangle(0, 0, r.Width, r.Height), new Rectangle(r.X, r.Y, r.Width, r.Height), GraphicsUnit.Pixel);
            }
            appliedRegion = CaptureRegion.FromClientRect(r.X, r.Y, r.Width, r.Height, clientBmp.Width, clientBmp.Height);
            clientBmp.Dispose();
            clientBmp = cropped;
        }

        sw.Stop();
        return new WindowCaptureResult
        {
            Bitmap = clientBmp,
            ElapsedMs = sw.ElapsedMilliseconds,
            Warning = warning,
            AppliedRegion = appliedRegion,
            Info = new WindowCaptureInfo
            {
                ProcessId = target.ProcessId,
                ProcessName = target.ProcessName,
                WindowTitle = target.WindowTitle,
                WindowClass = target.WindowClass,
                Width = clientBmp.Width,
                Height = clientBmp.Height,
                Dpi = geom.Dpi,
                CaptureMethod = method,
                ExecutablePath = target.ExecutablePath
            }
        };
    }

    /// <summary>
    /// Fast reusable-buffer frame capture into a top-down BGRA32 byte array for live video encoding.
    /// Automatically crops to <paramref name="region"/> when set and handles window resizes safely.
    /// </summary>
    public static bool TryCaptureFrameBgra(
        FoundTacSimWindow target,
        CaptureRegion? region,
        int targetWidth,
        int targetHeight,
        byte[] destinationBgra,
        ref Bitmap? scratchWindowBmp,
        ref Bitmap? scratchFrameBmp,
        out bool usedScreenFallback)
    {
        usedScreenFallback = false;
        if (!IsWindow(target.Handle) || IsIconic(target.Handle))
            return false;

        WindowClientGeometry geom;
        try { geom = GetClientGeometry(target); }
        catch { return false; }

        if (geom.ClientWidth < 2 || geom.ClientHeight < 2)
            return false;

        if (scratchWindowBmp == null || scratchWindowBmp.Width != geom.WindowWidth || scratchWindowBmp.Height != geom.WindowHeight)
        {
            scratchWindowBmp?.Dispose();
            scratchWindowBmp = null;
            scratchWindowBmp = new Bitmap(geom.WindowWidth, geom.WindowHeight, PixelFormat.Format32bppArgb);
        }

        bool printed;
        using (var g = Graphics.FromImage(scratchWindowBmp))
        {
            IntPtr hdc = g.GetHdc();
            try { printed = PrintWindow(target.Handle, hdc, PW_RENDERFULLCONTENT); }
            finally { g.ReleaseHdc(hdc); }
        }

        PixelRect crop = region != null
            ? region.ResolveForClient(geom.ClientWidth, geom.ClientHeight, evenAlign: false)
            : new PixelRect { X = 0, Y = 0, Width = geom.ClientWidth, Height = geom.ClientHeight };

        if (scratchFrameBmp == null || scratchFrameBmp.Width != targetWidth || scratchFrameBmp.Height != targetHeight)
        {
            scratchFrameBmp?.Dispose();
            scratchFrameBmp = null;
            scratchFrameBmp = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppArgb);
        }

        bool needScreenBitBlt = !printed;
        if (printed)
        {
            using var g = Graphics.FromImage(scratchFrameBmp);
            g.InterpolationMode = (crop.Width == targetWidth && crop.Height == targetHeight)
                ? System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor
                : System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(
                scratchWindowBmp,
                new Rectangle(0, 0, targetWidth, targetHeight),
                new Rectangle(geom.ClientOffsetX + crop.X, geom.ClientOffsetY + crop.Y, crop.Width, crop.Height),
                GraphicsUnit.Pixel);

            if (IsNearlyAllBlack(scratchFrameBmp) && GetForegroundWindow() == target.Handle)
                needScreenBitBlt = true;
        }

        if (needScreenBitBlt)
        {
            if (GetForegroundWindow() != target.Handle)
                return printed;

            if (crop.Width == targetWidth && crop.Height == targetHeight)
            {
                using var g = Graphics.FromImage(scratchFrameBmp);
                IntPtr dstHdc = g.GetHdc();
                IntPtr srcHdc = GetDC(IntPtr.Zero);
                try
                {
                    if (!BitBlt(dstHdc, 0, 0, targetWidth, targetHeight, srcHdc, geom.ScreenX + crop.X, geom.ScreenY + crop.Y, SRCCOPY | CAPTUREBLT))
                        return printed;
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, srcHdc);
                    g.ReleaseHdc(dstHdc);
                }
            }
            else
            {
                using var cropBmp = new Bitmap(crop.Width, crop.Height, PixelFormat.Format32bppArgb);
                using (var gCrop = Graphics.FromImage(cropBmp))
                {
                    IntPtr dstHdc = gCrop.GetHdc();
                    IntPtr srcHdc = GetDC(IntPtr.Zero);
                    try
                    {
                        if (!BitBlt(dstHdc, 0, 0, crop.Width, crop.Height, srcHdc, geom.ScreenX + crop.X, geom.ScreenY + crop.Y, SRCCOPY | CAPTUREBLT))
                            return printed;
                    }
                    finally
                    {
                        ReleaseDC(IntPtr.Zero, srcHdc);
                        gCrop.ReleaseHdc(dstHdc);
                    }
                }
                using var gOut = Graphics.FromImage(scratchFrameBmp);
                gOut.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                gOut.DrawImage(cropBmp, new Rectangle(0, 0, targetWidth, targetHeight), new Rectangle(0, 0, crop.Width, crop.Height), GraphicsUnit.Pixel);
            }
            usedScreenFallback = true;
        }

        CopyBitmapToBgraBytes(scratchFrameBmp, destinationBgra);
        return true;
    }

    public static void CopyBitmapToBgraBytes(Bitmap bmp, byte[] destinationBgra)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = bmp.Width * 4;
            if (data.Stride == rowBytes)
            {
                Marshal.Copy(data.Scan0, destinationBgra, 0, rowBytes * bmp.Height);
            }
            else
            {
                for (int y = 0; y < bmp.Height; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), destinationBgra, y * rowBytes, rowBytes);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>
    /// What to do when PrintWindow gave no picture or a black one. The screen is copied only while the
    /// game is in front: otherwise the copy would show another program under the name of the game.
    /// </summary>
    public static (Bitmap Picture, string Method, string? Warning) ChooseFallback(Bitmap? printed, bool gameInFront, Func<Bitmap?> copyScreen)
    {
        if (gameInFront && copyScreen() is { } copy)
        {
            printed?.Dispose();
            return (copy, "ScreenBitBlt", "The picture is a copy of the screen, because the window gave none or a black one. Windows on top of the game are in it.");
        }
        if (printed != null)
            return (printed, "PrintWindow", "The picture is nearly black.");
        throw new InvalidOperationException(gameInFront
            ? "Windows gave no picture of the game window. Try again."
            : "Windows gave no picture of the game window. Bring the game to the front and try again.");
    }

    private static Bitmap? TryCaptureWithPrintWindow(IntPtr hwnd, int ww, int wh, int ox, int oy, int cropW, int cropH)
    {
        using var fullBmp = new Bitmap(ww, wh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(fullBmp))
        {
            IntPtr hdc = g.GetHdc();
            try
            {
                if (!PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT))
                    return null;
            }
            finally
            {
                g.ReleaseHdc(hdc);
            }
        }

        var cropped = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(cropped))
        {
            g.DrawImage(fullBmp, new Rectangle(0, 0, cropW, cropH), new Rectangle(ox, oy, cropW, cropH), GraphicsUnit.Pixel);
        }
        return cropped;
    }

    private static Bitmap? CaptureFromScreenDc(int screenX, int screenY, int width, int height)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        bool copied;
        using var g = Graphics.FromImage(bmp);
        IntPtr destHdc = g.GetHdc();
        IntPtr srcHdc = GetDC(IntPtr.Zero);
        try
        {
            copied = BitBlt(destHdc, 0, 0, width, height, srcHdc, screenX, screenY, SRCCOPY | CAPTUREBLT);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, srcHdc);
            g.ReleaseHdc(destHdc);
        }
        if (copied) return bmp;
        bmp.Dispose();
        return null;
    }

    private static unsafe bool IsNearlyAllBlack(Bitmap bmp)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stepX = Math.Max(1, bmp.Width / 40);
            int stepY = Math.Max(1, bmp.Height / 40);
            int total = 0;
            int nonBlack = 0;
            byte* basePtr = (byte*)data.Scan0;
            for (int y = 0; y < bmp.Height; y += stepY)
            {
                byte* row = basePtr + y * data.Stride;
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    byte b = row[x * 4];
                    byte g = row[x * 4 + 1];
                    byte r = row[x * 4 + 2];
                    total++;
                    if (r > 3 || g > 3 || b > 3)
                        nonBlack++;
                }
            }
            return total > 0 && nonBlack < Math.Max(2, total / 200);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static string GetWindowTextString(IntPtr hwnd)
    {
        int len = GetWindowTextLength(hwnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        _ = GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string GetClassNameString(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        _ = GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, int rop);
}
