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
    public static readonly Color DisabledText = Color.FromArgb(132, 150, 178);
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
        var btn = new DarkButton(primary, danger)
        {
            Text = text,
            UseMnemonic = false,
            FlatStyle = FlatStyle.Flat,
            Font = primary ? UiFontBold : UiFont,
            ForeColor = primary ? Color.FromArgb(8, 14, 24) : (danger ? Danger : Text),
            BackColor = primary ? Accent : SurfaceElevated,
            Cursor = Cursors.Hand,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(width > 0 ? width : 0, 34),
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(4, 0, 4, 0)
        };
        btn.FlatAppearance.BorderColor = primary ? Accent : (danger ? Color.FromArgb(120, 48, 54) : Border);
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Color.FromArgb(34, 49, 76);
        btn.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(62, 145, 228) : Color.FromArgb(26, 38, 60);
        return btn;
    }

    public static CheckBox MakeCheckBox(string text, bool isChecked = false, Font? font = null) =>
        new DarkCheckBox
        {
            Text = text,
            Checked = isChecked,
            UseMnemonic = false,
            ForeColor = Text,
            BackColor = Color.Transparent,
            Font = font ?? SmallFont,
            AutoSize = true,
            Cursor = Cursors.Hand
        };

    private sealed class DarkButton : Button
    {
        private readonly bool _primary;
        private readonly bool _danger;

        public DarkButton(bool primary, bool danger)
        {
            _primary = primary;
            _danger = danger;
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            if (Enabled)
            {
                base.OnPaint(pevent);
                return;
            }

            Color bg = _primary
                ? Color.FromArgb(28, 50, 78)
                : (_danger ? Color.FromArgb(44, 24, 28) : Color.FromArgb(18, 26, 40));
            Color border = Color.FromArgb(42, 58, 84);

            using (var br = new SolidBrush(bg))
                pevent.Graphics.FillRectangle(br, ClientRectangle);
            using (var pen = new Pen(border))
                pevent.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            TextRenderer.DrawText(
                pevent.Graphics,
                Text,
                Font,
                ClientRectangle,
                DisabledText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private sealed class DarkCheckBox : CheckBox
    {
        protected override void OnPaint(PaintEventArgs pevent)
        {
            if (Enabled)
            {
                base.OnPaint(pevent);
                return;
            }

            Color bg = BackColor;
            if (bg == Color.Transparent)
            {
                Control? p = Parent;
                while (p != null && p.BackColor == Color.Transparent) p = p.Parent;
                bg = p?.BackColor ?? Surface;
            }
            using (var br = new SolidBrush(bg))
                pevent.Graphics.FillRectangle(br, ClientRectangle);

            var state = Checked
                ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedDisabled
                : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled;
            Size glyph = CheckBoxRenderer.GetGlyphSize(pevent.Graphics, state);
            int boxSize = Math.Max(13, Math.Min(glyph.Width, glyph.Height));
            int gx = Padding.Left + 1;
            int gy = Math.Max(0, (Height - boxSize) / 2);
            var boxRect = new Rectangle(gx, gy, boxSize, boxSize);

            using (var fill = new SolidBrush(Checked ? Color.FromArgb(34, 54, 82) : Color.FromArgb(16, 23, 36)))
                pevent.Graphics.FillRectangle(fill, boxRect);
            using (var pen = new Pen(Color.FromArgb(72, 92, 122)))
                pevent.Graphics.DrawRectangle(pen, boxRect.X, boxRect.Y, boxRect.Width - 1, boxRect.Height - 1);

            if (Checked)
            {
                var prevMode = pevent.Graphics.SmoothingMode;
                pevent.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var checkPen = new Pen(DisabledText, Math.Max(1.6f, boxSize / 7.5f));
                pevent.Graphics.DrawLines(checkPen, [
                    new PointF(boxRect.X + boxSize * 0.22f, boxRect.Y + boxSize * 0.52f),
                    new PointF(boxRect.X + boxSize * 0.43f, boxRect.Y + boxSize * 0.74f),
                    new PointF(boxRect.X + boxSize * 0.80f, boxRect.Y + boxSize * 0.28f)
                ]);
                pevent.Graphics.SmoothingMode = prevMode;
            }

            int textX = gx + boxSize + Math.Max(5, boxSize / 3);
            var textRect = new Rectangle(textX, 0, Math.Max(0, Width - textX), Height);
            TextRenderer.DrawText(
                pevent.Graphics,
                Text,
                Font,
                textRect,
                DisabledText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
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
