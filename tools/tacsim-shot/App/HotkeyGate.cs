using System.Runtime.InteropServices;

namespace TacSimShot.App;

/// <summary>
/// Holds the global hotkeys only while the game or this tool is in front. In every other program
/// the keys keep their own meaning.
/// </summary>
public sealed class HotkeyGate
{
    private readonly Func<int, HotkeyBinding, bool> _register;
    private readonly Action<int> _unregister;
    private readonly Func<bool> _isInFront;
    private readonly Dictionary<int, HotkeyBinding> _wanted = new();
    private readonly HashSet<int> _held = new();

    public HotkeyGate(Func<int, HotkeyBinding, bool> register, Action<int> unregister, Func<bool> isInFront)
    {
        _register = register;
        _unregister = unregister;
        _isInFront = isInFront;
    }

    public static HotkeyGate ForWindow(Func<IntPtr> window, Func<bool> isInFront) => new(
        (id, key) => RegisterHotKey(window(), id, key.Modifiers, key.VirtualKey),
        id => UnregisterHotKey(window(), id),
        isInFront);

    public bool IsInFront => _isInFront();

    /// <summary>
    /// Takes a hotkey into the gate. False when another program has it now; the gate then tries
    /// again each time the game comes to the front.
    /// </summary>
    public bool Set(int id, HotkeyBinding key)
    {
        if (_held.Remove(id)) _unregister(id);
        _wanted[id] = key;
        bool free = _register(id, key);
        if (free) _held.Add(id);
        Update();
        return free;
    }

    /// <summary>To be called whenever another window may have come to the front.</summary>
    public void Update()
    {
        if (_wanted.Count == 0) return;
        bool inFront = _isInFront();
        foreach (var (id, key) in _wanted)
        {
            if (inFront && !_held.Contains(id))
            {
                if (_register(id, key)) _held.Add(id);
            }
            else if (!inFront && _held.Remove(id))
            {
                _unregister(id);
            }
        }
    }

    public void Clear()
    {
        foreach (int id in _held)
            _unregister(id);
        _held.Clear();
        _wanted.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

/// <summary>
/// Calls back on this thread when another window comes to the front, and once a second in case
/// Windows did not tell. Needs a message loop.
/// </summary>
public sealed class ForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 3;
    private const uint WINEVENT_OUTOFCONTEXT = 0;

    private readonly WinEventProc _callback; // Kept here: Windows holds only the pointer
    private readonly IntPtr _hook;
    private readonly System.Windows.Forms.Timer _timer;

    public ForegroundWatcher(Action changed)
    {
        _callback = (_, _, _, _, _, _, _) => changed();
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT);
        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => changed();
        _timer.Start();
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _timer.Dispose();
    }

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
