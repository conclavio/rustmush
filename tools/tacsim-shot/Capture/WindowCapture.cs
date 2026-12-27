using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using TacSimShot.Models;

namespace TacSimShot.Capture;

public sealed class WindowCaptureResult : IDisposable
{
    public required Bitmap Bitmap { get; init; }
    public required WindowCaptureInfo Info { get; init; }
    public required long ElapsedMs { get; init; }

    /// <summary>What is not as usual about the picture, or null.</summary>
    public string? Warning { get; init; }

    public void Dispose() => Bitmap.Dispose();
}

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
    public static bool IsGameOrThisToolInFront(string processNameFilter, string titleFilter)
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == Environment.ProcessId) return true;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return IsGame((int)pid, p.ProcessName, GetWindowTextString(hwnd), GetClassNameString(hwnd), processNameFilter, titleFilter);
        }
        catch
        {
            return false; // The process ended meanwhile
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

    public static WindowCaptureResult CaptureClientArea(FoundTacSimWindow target)
    {
        EnsurePerMonitorDpiAwareness();
        var sw = Stopwatch.StartNew();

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

        string method = "PrintWindow";
        string? warning = null;
        Bitmap? clientBmp = TryCaptureWithPrintWindow(target.Handle, ww, wh, ox, oy, cropW, cropH);

        if (clientBmp == null || IsNearlyAllBlack(clientBmp))
        {
            (clientBmp, method, warning) = ChooseFallback(
                clientBmp,
                gameInFront: GetForegroundWindow() == target.Handle,
                () => CaptureFromScreenDc(clientOrigin.X, clientOrigin.Y, cw, ch));
        }

        sw.Stop();
        return new WindowCaptureResult
        {
            Bitmap = clientBmp,
            ElapsedMs = sw.ElapsedMilliseconds,
            Warning = warning,
            Info = new WindowCaptureInfo
            {
                ProcessId = target.ProcessId,
                ProcessName = target.ProcessName,
                WindowTitle = target.WindowTitle,
                WindowClass = target.WindowClass,
                Width = clientBmp.Width,
                Height = clientBmp.Height,
                Dpi = dpi,
                CaptureMethod = method,
                ExecutablePath = target.ExecutablePath
            }
        };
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
