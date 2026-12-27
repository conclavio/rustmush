using System.ComponentModel;
using System.Drawing;

namespace TacSimShot.App;

/// <summary>
/// Interactive hotkey capture box: click to arm, press any key or modifier+key chord
/// (e.g. F4, Ctrl+Shift+F9, Ctrl+Alt+S), and it formats and validates via HotkeyParser.
/// </summary>
public sealed class HotkeyRecorderBox : TextBox
{
    private string _currentSpec;
    private bool _recording;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string HotkeySpec
    {
        get => _currentSpec;
        set
        {
            _currentSpec = value;
            if (!_recording)
                UpdateDisplay();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AllowNone { get; set; }
    public event EventHandler? HotkeyChanged;

    public HotkeyRecorderBox(string initialSpec = "F4", bool allowNone = false)
    {
        AllowNone = allowNone;
        _currentSpec = initialSpec;
        ReadOnly = true;
        BackColor = DarkTheme.InputBg;
        ForeColor = DarkTheme.Text;
        BorderStyle = BorderStyle.FixedSingle;
        Font = DarkTheme.UiFontBold;
        TextAlign = HorizontalAlignment.Center;
        Cursor = Cursors.Hand;
        UpdateDisplay();
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        _recording = true;
        BackColor = Color.FromArgb(20, 42, 72);
        ForeColor = DarkTheme.Accent;
        Text = "Press key chord... (Esc cancels)";
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        _recording = false;
        UpdateDisplay();
    }

    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        if (e.KeyCode == Keys.Escape)
        {
            _recording = false;
            UpdateDisplay();
            Parent?.Focus();
            return;
        }

        // Ignore lone modifier presses while waiting for the primary key
        if (e.KeyCode is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey
            or Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey
            or Keys.Menu or Keys.LMenu or Keys.RMenu
            or Keys.LWin or Keys.RWin)
        {
            return;
        }

        string? keyToken = MapKeysToToken(e.KeyCode);
        if (keyToken == null)
        {
            Text = $"Unsupported key ({e.KeyCode})";
            ForeColor = DarkTheme.Warning;
            return;
        }

        var parts = new List<string>();
        if (e.Control) parts.Add("Ctrl");
        if (e.Shift) parts.Add("Shift");
        if (e.Alt) parts.Add("Alt");
        parts.Add(keyToken);

        string candidate = string.Join("+", parts);
        if (!HotkeyParser.TryParse(candidate, out var parsed, out string? err) || parsed == null)
        {
            Text = err ?? "Invalid hotkey";
            ForeColor = DarkTheme.Danger;
            return;
        }

        _currentSpec = parsed.CanonicalName;
        _recording = false;
        UpdateDisplay();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearHotkey()
    {
        if (!AllowNone) return;
        _currentSpec = "none";
        _recording = false;
        UpdateDisplay();
        HotkeyChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateDisplay()
    {
        BackColor = DarkTheme.InputBg;
        bool isNone = string.IsNullOrWhiteSpace(_currentSpec) ||
                      _currentSpec.Equals("none", StringComparison.OrdinalIgnoreCase);
        ForeColor = isNone ? DarkTheme.Muted : DarkTheme.Text;
        Text = isNone ? "(Disabled)" : _currentSpec;
    }

    public static string? MapKeysToToken(Keys keyCode)
    {
        if (keyCode >= Keys.F1 && keyCode <= Keys.F12)
            return $"F{(int)(keyCode - Keys.F1) + 1}";
        if (keyCode >= Keys.A && keyCode <= Keys.Z)
            return keyCode.ToString();
        if (keyCode >= Keys.D0 && keyCode <= Keys.D9)
            return ((char)('0' + (keyCode - Keys.D0))).ToString();
        if (keyCode >= Keys.NumPad0 && keyCode <= Keys.NumPad9)
            return $"Numpad{(int)(keyCode - Keys.NumPad0)}";

        return keyCode switch
        {
            Keys.PrintScreen => "PrintScreen",
            Keys.Scroll => "ScrollLock",
            Keys.Pause => "Pause",
            Keys.Insert => "Insert",
            Keys.Delete => "Delete",
            Keys.Home => "Home",
            Keys.End => "End",
            Keys.PageUp => "PageUp",
            Keys.PageDown => "PageDown",
            Keys.Back => "Back",
            Keys.Space => "Space",
            Keys.Multiply => "Multiply",
            Keys.Add => "Add",
            Keys.Subtract => "Subtract",
            Keys.Divide => "Divide",
            Keys.Oemtilde => "Tilde",
            _ => null
        };
    }
}
