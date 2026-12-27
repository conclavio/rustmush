using System.Drawing;
using System.Runtime.InteropServices;

namespace TacSimShot.App;

public static class DarkTheme
{
    public static readonly Color Bg = Color.FromArgb(11, 16, 25);
    public static readonly Color Surface = Color.FromArgb(18, 26, 40);
    public static readonly Color SurfaceElevated = Color.FromArgb(24, 35, 54);
    public static readonly Color InputBg = Color.FromArgb(14, 21, 34);
    public static readonly Color Border = Color.FromArgb(39, 55, 82);
    public static readonly Color Accent = Color.FromArgb(78, 168, 255);
    public static readonly Color AccentHover = Color.FromArgb(98, 182, 255);
    public static readonly Color Success = Color.FromArgb(58, 210, 159);
    public static readonly Color Warning = Color.FromArgb(247, 185, 85);
    public static readonly Color Danger = Color.FromArgb(242, 100, 100);
    public static readonly Color Text = Color.FromArgb(232, 239, 250);
    public static readonly Color Muted = Color.FromArgb(143, 164, 194);
    public static readonly Color Selection = Color.FromArgb(31, 52, 84);

    public static readonly Font UiFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font UiFontBold = new("Segoe UI Semibold", 9.5f, FontStyle.Bold);
    public static readonly Font SmallFont = new("Segoe UI", 8.5f, FontStyle.Regular);
    public static readonly Font SmallBold = new("Segoe UI Semibold", 8.5f, FontStyle.Bold);
    public static readonly Font TitleFont = new("Segoe UI Semibold", 11.5f, FontStyle.Bold);
    public static readonly Font MonoFont = new("Consolas", 9.25f, FontStyle.Regular);

    public static void EnableDarkTitleBar(Form form)
    {
        if (!form.IsHandleCreated) return;
        int dark = 1;
        // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+ / Win11), 19 = older Win10
        if (DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(form.Handle, 19, ref dark, sizeof(int));
    }

    public static Button MakeButton(string text, bool primary = false, bool danger = false, int width = 0)
    {
        var btn = new Button
        {
            Text = text,
            UseMnemonic = false,
            FlatStyle = FlatStyle.Flat,
            Font = primary ? UiFontBold : UiFont,
            ForeColor = primary ? Color.FromArgb(8, 14, 24) : (danger ? Danger : Text),
            BackColor = primary ? Accent : SurfaceElevated,
            Cursor = Cursors.Hand,
            AutoSize = width <= 0,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(width > 0 ? width : 0, 34),
            Height = 34,
            Padding = new Padding(10, 2, 10, 2),
            Margin = new Padding(4, 0, 4, 0)
        };
        if (width > 0) btn.Width = width;
        btn.FlatAppearance.BorderColor = primary ? Accent : (danger ? Color.FromArgb(120, 48, 54) : Border);
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Color.FromArgb(34, 49, 76);
        btn.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(62, 145, 228) : Color.FromArgb(26, 38, 60);
        return btn;
    }

    public static TextBox MakeTextBox(string? placeholder = null)
    {
        var tb = new TextBox
        {
            BackColor = InputBg,
            ForeColor = Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = UiFont
        };
        if (!string.IsNullOrEmpty(placeholder))
            tb.PlaceholderText = placeholder;
        return tb;
    }

    public static ToolStripProfessionalRenderer CreateMenuRenderer() =>
        new ToolStripProfessionalRenderer(new DarkMenuColorTable());

    private sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Accent;
        public override Color MenuItemSelected => Selection;
        public override Color MenuItemSelectedGradientBegin => Selection;
        public override Color MenuItemSelectedGradientEnd => Selection;
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
