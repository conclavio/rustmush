using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Media;
using System.Runtime.InteropServices;
using TacSimShot.Capture;
using TacSimShot.Session;

namespace TacSimShot.App;

public sealed class DaemonConfig
{
    public required SessionStore Store { get; init; }
    public required CaptureOptions CaptureOptions { get; init; }
    public required HotkeyBinding CaptureHotkey { get; init; }
    public HotkeyBinding? UndoHotkey { get; init; }
    public bool ShowToast { get; init; } = true;
    public bool PlaySound { get; init; } = true;
}

/// <summary>
/// Windows message-loop daemon with global RegisterHotKey listener, system tray icon,
/// non-focus-stealing HUD toast, and live console status logging.
/// </summary>
public sealed class TrayDaemonApp : ApplicationContext
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID_CAPTURE = 1;
    private const int HOTKEY_ID_UNDO = 2;

    private readonly DaemonConfig _config;
    private readonly HotkeyMessageWindow _hotkeyWindow;
    private readonly NotifyIcon _trayIcon;
    private readonly ToastOverlayForm? _toast;
    private readonly Icon _iconHandle;
    private int _captureInFlight;

    public TrayDaemonApp(DaemonConfig config)
    {
        _config = config;
        _hotkeyWindow = new HotkeyMessageWindow(OnHotkeyPressed);
        _toast = config.ShowToast ? new ToastOverlayForm() : null;

        if (!RegisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_CAPTURE, config.CaptureHotkey.Modifiers, config.CaptureHotkey.VirtualKey))
        {
            int err = Marshal.GetLastWin32Error();
            DisposeResources();
            throw new InvalidOperationException(
                $"Failed to register global capture hotkey '{config.CaptureHotkey.CanonicalName}' (Win32 error {err}). " +
                "Another app may already own it; try passing --hotkey Ctrl+Shift+F9.");
        }

        bool undoRegistered = false;
        if (config.UndoHotkey != null)
        {
            undoRegistered = RegisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_UNDO, config.UndoHotkey.Modifiers, config.UndoHotkey.VirtualKey);
            if (!undoRegistered)
                Console.WriteLine($"[warn] Could not register undo hotkey '{config.UndoHotkey.CanonicalName}' (continuing without undo hotkey).");
        }

        _iconHandle = BuildTrayIcon();
        var menu = new ContextMenuStrip();
        menu.Items.Add($"Capture Now ({config.CaptureHotkey.CanonicalName})", null, (_, _) => TriggerCapture());
        if (config.UndoHotkey != null)
            menu.Items.Add($"Undo Last Shot ({config.UndoHotkey.CanonicalName})", null, (_, _) => TriggerUndo());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open Session Folder", null, (_, _) => OpenPath(_config.Store.OutputDirectory));
        menu.Items.Add("Open Design Gallery (index.html)", null, (_, _) =>
        {
            if (!File.Exists(_config.Store.IndexHtmlPath))
                _config.Store.RebuildIndex();
            OpenPath(_config.Store.IndexHtmlPath);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());

        _trayIcon = new NotifyIcon
        {
            Icon = _iconHandle,
            Text = $"TacSim Shot ({config.CaptureHotkey.CanonicalName})",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => OpenPath(_config.Store.OutputDirectory);

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            if (!_hotkeyWindow.IsDisposed)
                _hotkeyWindow.BeginInvokeExit(ExitThread);
            else
                ExitThread();
        };

        Console.WriteLine("=================================================================");
        Console.WriteLine("  tacsim-shot — TacSim 3D Design Screenshot Collector (Windows)");
        Console.WriteLine("=================================================================");
        Console.WriteLine($"  Capture hotkey : {config.CaptureHotkey.CanonicalName}");
        if (undoRegistered && config.UndoHotkey != null)
            Console.WriteLine($"  Undo hotkey    : {config.UndoHotkey.CanonicalName}");
        Console.WriteLine($"  Output folder  : {config.Store.OutputDirectory}");
        Console.WriteLine($"  Next sequence  : #{config.Store.Manifest.NextSequence:D3} ({config.Store.Manifest.Shots.Count} existing shots)");
        Console.WriteLine($"  Memory reader  : {(config.CaptureOptions.EnableMemory ? "enabled (read-only Mono)" : "disabled")}");
        Console.WriteLine($"  CV + WinRT OCR : {(config.CaptureOptions.EnableOcr ? "enabled" : "CV only (OCR off)")}");
        Console.WriteLine("  Press the capture hotkey anytime while playing. Ctrl+C or Tray -> Exit to stop.");
        Console.WriteLine();
    }

    private void OnHotkeyPressed(int id)
    {
        if (id == HOTKEY_ID_CAPTURE)
            TriggerCapture();
        else if (id == HOTKEY_ID_UNDO)
            TriggerUndo();
    }

    private async void TriggerCapture()
    {
        if (Interlocked.Exchange(ref _captureInFlight, 1) != 0)
            return;

        try
        {
            // Hide any previous toast before capturing so rapid presses never catch the toast
            _toast?.HideImmediately();

            var win = WindowCapture.FindTacSimWindow(_config.CaptureOptions.ProcessName, _config.CaptureOptions.WindowTitleFilter);
            IntPtr? anchorHwnd = win?.Handle;

            var shot = await CaptureOrchestrator.CaptureOnceAsync(_config.Store, _config.CaptureOptions);
            var m = shot.Meta;

            string modalsInfo = m.OpenModals.Count > 0 ? $" | Modals: {string.Join(", ", m.OpenModals)}" : string.Empty;
            string memInfo = m.Diagnostics.MemoryAttached
                ? $"Mem: {m.PanelFeedKeys.Count} panels"
                : "OCR fallback";

            Console.WriteLine(
                $"[#{m.Sequence:D3}] {m.FileName} ({m.Window.Width}x{m.Window.Height}, {shot.Entry.FileSizeBytes / 1024} KB, {shot.TotalMs} ms)");
            Console.WriteLine(
                $"       Title: {m.InferredTitle} | Loc: {m.Location}{(m.RoomId != null ? $" ({m.RoomId})" : "")}{modalsInfo}");
            Console.WriteLine(
                $"       {memInfo} | OCR: {m.Diagnostics.OcrLineCount} lines | UI coverage: {m.Diagnostics.UiCoverageRatio:P0}");

            if (_config.PlaySound)
                SystemSounds.Asterisk.Play();

            _toast?.ShowToast(
                $"#{m.Sequence:D3} {m.InferredTitle}",
                $"{m.FileName} · {memInfo} · {shot.TotalMs} ms",
                isError: false,
                anchorWindowHandle: anchorHwnd);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[error] Capture failed: {ex.Message}");
            if (_config.PlaySound)
                SystemSounds.Hand.Play();
            _toast?.ShowToast("TacSim Shot Failed", ex.Message, isError: true);
        }
        finally
        {
            Interlocked.Exchange(ref _captureInFlight, 0);
        }
    }

    private void TriggerUndo()
    {
        if (Interlocked.CompareExchange(ref _captureInFlight, 0, 0) != 0)
            return;

        var removed = _config.Store.UndoLastShot();
        if (removed == null)
        {
            Console.WriteLine("[undo] No screenshots to undo.");
            _toast?.ShowToast("Undo", "No screenshots in session to undo.", isError: true);
            return;
        }

        Console.WriteLine($"[undo] Removed #{removed.Sequence:D3}: {removed.FileName}");
        if (_config.PlaySound)
            SystemSounds.Exclamation.Play();
        _toast?.ShowToast($"Undid #{removed.Sequence:D3}", $"Deleted {removed.FileName}", isError: false);
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[warn] Failed to open '{path}': {ex.Message}");
        }
    }

    private static Icon BuildTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(18, 32, 54));
            using var pen = new Pen(Color.FromArgb(78, 168, 255), 2f);
            using var lens = new SolidBrush(Color.FromArgb(58, 210, 159));
            g.FillRectangle(bg, 2, 7, 28, 20);
            g.DrawRectangle(pen, 2, 7, 28, 20);
            g.FillRectangle(bg, 10, 3, 12, 5);
            g.DrawRectangle(pen, 10, 3, 12, 5);
            g.FillEllipse(lens, 11, 12, 10, 10);
        }
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    protected override void ExitThreadCore()
    {
        DisposeResources();
        base.ExitThreadCore();
    }

    private void DisposeResources()
    {
        if (_hotkeyWindow.Handle != IntPtr.Zero)
        {
            UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_CAPTURE);
            UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_ID_UNDO);
        }
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _toast?.Dispose();
        _hotkeyWindow.DestroyHandle();
        _iconHandle?.Dispose();
    }

    private sealed class HotkeyMessageWindow : NativeWindow
    {
        private const int WM_APP_EXIT = 0x8001;
        private readonly Action<int> _onHotkey;
        private Action? _exitAction;
        public bool IsDisposed { get; private set; }

        public HotkeyMessageWindow(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams { Caption = "TacSimShotHotkeySink" });
        }

        public void BeginInvokeExit(Action exitAction)
        {
            _exitAction = exitAction;
            if (Handle != IntPtr.Zero)
                PostMessage(Handle, WM_APP_EXIT, IntPtr.Zero, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                _onHotkey(m.WParam.ToInt32());
                return;
            }
            if (m.Msg == WM_APP_EXIT)
            {
                IsDisposed = true;
                _exitAction?.Invoke();
                return;
            }
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
