namespace TacSimShot.App;

public sealed record HotkeyBinding(uint Modifiers, uint VirtualKey, string CanonicalName);

public static class HotkeyParser
{
    public const uint MOD_NONE = 0x0000;
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    private static readonly Dictionary<string, (uint vk, string label)> SpecialKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["F1"] = (0x70, "F1"),
        ["F2"] = (0x71, "F2"),
        ["F3"] = (0x72, "F3"),
        ["F4"] = (0x73, "F4"),
        ["F5"] = (0x74, "F5"),
        ["F6"] = (0x75, "F6"),
        ["F7"] = (0x76, "F7"),
        ["F8"] = (0x77, "F8"),
        ["F9"] = (0x78, "F9"),
        ["F10"] = (0x79, "F10"),
        ["F11"] = (0x7A, "F11"),
        ["F12"] = (0x7B, "F12"),
        ["PRINTSCREEN"] = (0x2C, "PrintScreen"),
        ["PRTSC"] = (0x2C, "PrintScreen"),
        ["SNAPSHOT"] = (0x2C, "PrintScreen"),
        ["SCROLLLOCK"] = (0x91, "ScrollLock"),
        ["PAUSE"] = (0x13, "Pause"),
        ["INSERT"] = (0x2D, "Insert"),
        ["INS"] = (0x2D, "Insert"),
        ["DELETE"] = (0x2E, "Delete"),
        ["DEL"] = (0x2E, "Delete"),
        ["HOME"] = (0x24, "Home"),
        ["END"] = (0x23, "End"),
        ["PAGEUP"] = (0x21, "PageUp"),
        ["PGUP"] = (0x21, "PageUp"),
        ["PAGEDOWN"] = (0x22, "PageDown"),
        ["PGDN"] = (0x22, "PageDown"),
        ["BACK"] = (0x08, "Back"),
        ["BACKSPACE"] = (0x08, "Back"),
        ["SPACE"] = (0x20, "Space"),
        ["NUMPAD0"] = (0x60, "Numpad0"),
        ["NUMPAD1"] = (0x61, "Numpad1"),
        ["NUMPAD2"] = (0x62, "Numpad2"),
        ["NUMPAD3"] = (0x63, "Numpad3"),
        ["NUMPAD4"] = (0x64, "Numpad4"),
        ["NUMPAD5"] = (0x65, "Numpad5"),
        ["NUMPAD6"] = (0x66, "Numpad6"),
        ["NUMPAD7"] = (0x67, "Numpad7"),
        ["NUMPAD8"] = (0x68, "Numpad8"),
        ["NUMPAD9"] = (0x69, "Numpad9"),
        ["MULTIPLY"] = (0x6A, "Numpad*"),
        ["ADD"] = (0x6B, "Numpad+"),
        ["SUBTRACT"] = (0x6D, "Numpad-"),
        ["DIVIDE"] = (0x6F, "Numpad/"),
        ["OEM3"] = (0xC0, "`"),
        ["TILDE"] = (0xC0, "`")
    };

    public static bool TryParse(string spec, out HotkeyBinding? binding, out string? error)
    {
        binding = null;
        error = null;

        if (string.IsNullOrWhiteSpace(spec))
        {
            error = "Hotkey specification is empty.";
            return false;
        }

        string[] tokens = spec.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            error = $"Invalid hotkey '{spec}'.";
            return false;
        }

        uint mods = MOD_NONE;
        uint? vk = null;
        string? keyLabel = null;

        foreach (string tok in tokens)
        {
            switch (tok.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    mods |= MOD_CONTROL;
                    break;
                case "SHIFT":
                    mods |= MOD_SHIFT;
                    break;
                case "ALT":
                    mods |= MOD_ALT;
                    break;
                case "WIN":
                case "SUPER":
                    mods |= MOD_WIN;
                    break;
                default:
                    if (vk.HasValue)
                    {
                        error = $"Multiple non-modifier keys in hotkey '{spec}'.";
                        return false;
                    }
                    if (SpecialKeys.TryGetValue(tok, out var sp))
                    {
                        vk = sp.vk;
                        keyLabel = sp.label;
                    }
                    else if (tok.Length == 1 && char.IsAsciiLetterOrDigit(tok[0]))
                    {
                        char up = char.ToUpperInvariant(tok[0]);
                        vk = up;
                        keyLabel = up.ToString();
                    }
                    else
                    {
                        error = $"Unrecognized key token '{tok}' in hotkey '{spec}'.";
                        return false;
                    }
                    break;
            }
        }

        if (!vk.HasValue || keyLabel == null)
        {
            error = $"Hotkey '{spec}' must include a primary key (e.g. F4, Ctrl+Shift+F9, Ctrl+Alt+S).";
            return false;
        }

        if (mods == MOD_ALT && vk.Value == 0x73) // Alt+F4
        {
            error = "Refusing to bind Alt+F4 as a screenshot hotkey because it closes windows.";
            return false;
        }

        var parts = new List<string>();
        if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & MOD_WIN) != 0) parts.Add("Win");
        parts.Add(keyLabel);

        binding = new HotkeyBinding(mods | MOD_NOREPEAT, vk.Value, string.Join("+", parts));
        return true;
    }
}
