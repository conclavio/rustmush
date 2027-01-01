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

    public static double DpiScale(Control? c) =>
        Math.Max(1.0, ((c?.DeviceDpi ?? 96) > 0 ? (c?.DeviceDpi ?? 96) : 96) / 96.0);

    public static int S(Control? c, int px) => (int)Math.Round(px * DpiScale(c));

    /// <summary>
    /// Sizes a dialog cleanly for the active monitor's DPI without ever stretching across
    /// super-ultrawide screens (e.g. 7680px), optionally measuring <paramref name="measureRoot"/>
    /// at the capped width so all rows and action buttons remain visible at 125%–200% scaling.
    /// </summary>
    public static void FitAndCenterDialog(
        Form form,
        int logicalWidth,
        int logicalHeight,
        int minLogicalWidth = 0,
        int minLogicalHeight = 0,
        Control? measureRoot = null,
        int extraLogicalHeight = 0)
    {
        Rectangle area = (form.Owner != null ? Screen.FromControl(form.Owner) : Screen.FromControl(form)).WorkingArea;
        int margin = S(form, 40);
        int maxW = Math.Max(S(form, 420), area.Width - margin);
        int maxH = Math.Max(S(form, 340), area.Height - margin);

        // Strictly honor logicalWidth * DPI scale so wide/ultrawide displays never blow dialogs up.
        int targetW = Math.Min(maxW, S(form, logicalWidth));
        int targetH = S(form, logicalHeight);

        if (measureRoot != null)
        {
            form.ClientSize = new Size(targetW, Math.Min(maxH, targetH));
            measureRoot.PerformLayout();
            int prefH = measureRoot.GetPreferredSize(new Size(targetW, 0)).Height + S(form, extraLogicalHeight);
            targetH = Math.Max(targetH, prefH);
        }

        targetH = Math.Min(maxH, targetH);

        if (form.FormBorderStyle is FormBorderStyle.Sizable or FormBorderStyle.SizableToolWindow)
        {
            int minW = Math.Min(maxW, S(form, minLogicalWidth > 0 ? minLogicalWidth : Math.Min(logicalWidth, 720)));
            int minH = Math.Min(maxH, S(form, minLogicalHeight > 0 ? minLogicalHeight : Math.Min(logicalHeight, 480)));
            form.MinimumSize = new Size(Math.Min(minW, targetW), Math.Min(minH, targetH));
        }

        form.ClientSize = new Size(targetW, targetH);

        int left = form.Owner != null
            ? form.Owner.Left + (form.Owner.Width - form.Width) / 2
            : area.Left + (area.Width - form.Width) / 2;
        int top = form.Owner != null
            ? form.Owner.Top + (form.Owner.Height - form.Height) / 2
            : area.Top + (area.Height - form.Height) / 2;

        form.Location = new Point(
            Math.Clamp(left, area.Left, Math.Max(area.Left, area.Right - form.Width)),
            Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - form.Height)));
    }

    public static Button MakeScaledButton(
        Control dpiHost,
        string text,
        bool primary = false,
        bool danger = false,
        int minLogicalWidth = 0,
        int minLogicalHeight = 32,
        int padX = 10,
        int padY = 4)
    {
        var btn = MakeButton(text, primary: primary, danger: danger, width: 0);
        btn.MinimumSize = new Size(minLogicalWidth > 0 ? S(dpiHost, minLogicalWidth) : 0, S(dpiHost, minLogicalHeight));
        btn.Padding = new Padding(S(dpiHost, padX), S(dpiHost, padY), S(dpiHost, padX), S(dpiHost, padY));
        return btn;
    }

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

    /// <summary>
    /// Safely assigns <see cref="SplitContainer.SplitterDistance"/> clamped to the container's
    /// actual current bounds so compact/high-DPI windows or unselected tabs never throw
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    public static bool SetSafeSplitterDistance(SplitContainer sc, int desired)
    {
        if (sc.IsDisposed) return false;
        int extent = sc.Orientation == Orientation.Horizontal ? sc.Height : sc.Width;
        int max = extent - sc.Panel2MinSize - sc.SplitterWidth;
        if (max < sc.Panel1MinSize) return false;
        int clamped = Math.Clamp(desired, sc.Panel1MinSize, max);
        if (sc.SplitterDistance != clamped)
            sc.SplitterDistance = clamped;
        return true;
    }

    /// <summary>
    /// A wrapping <see cref="FlowLayoutPanel"/> with <see cref="AutoSizeMode.GrowAndShrink"/>
    /// that computes its exact wrapped height for the offered width and keeps its docked height
    /// synchronized when resized or when child visibility changes.
    /// </summary>
    public sealed class WrappingFlowPanel : FlowLayoutPanel
    {
        private int _lastWidth;
        private int _lastDesiredHeight = -1;
        private bool _syncing;

        public WrappingFlowPanel()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = true;
            FlowDirection = FlowDirection.LeftToRight;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int width = proposedSize.Width;
            if (WrapContents && (width <= 0 || width >= int.MaxValue / 2))
            {
                if (Width > 0 && Dock is DockStyle.Top or DockStyle.Bottom)
                    width = Width;
                else
                    return base.GetPreferredSize(Size.Empty);
            }

            return base.GetPreferredSize(width > 0 && width < int.MaxValue / 2
                ? new Size(width, 0)
                : proposedSize);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            SyncHeight();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width > 0 && Width != _lastWidth)
            {
                _lastWidth = Width;
                SyncHeight();
            }
        }

        private void SyncHeight()
        {
            if (!WrapContents || _syncing || Width <= 0 || Parent == null) return;
            int desiredH = base.GetPreferredSize(new Size(Width, 0)).Height;
            if (desiredH < 0) return;

            if (Dock is DockStyle.Top or DockStyle.Bottom)
            {
                if (Math.Abs(desiredH - Height) <= 1)
                {
                    _lastDesiredHeight = desiredH;
                    return;
                }
                _syncing = true;
                try
                {
                    _lastDesiredHeight = desiredH;
                    AutoSize = false;
                    Height = desiredH;
                    Parent.PerformLayout();
                }
                finally
                {
                    _syncing = false;
                }
            }
            else if (desiredH != _lastDesiredHeight)
            {
                _syncing = true;
                try
                {
                    _lastDesiredHeight = desiredH;
                    Parent.PerformLayout();
                }
                finally
                {
                    _syncing = false;
                }
            }
        }
    }

    /// <summary>
    /// A <see cref="Panel"/> whose <see cref="GetPreferredSize"/> propagates the available width
    /// down to <see cref="DockStyle.Top"/>, <see cref="DockStyle.Bottom"/>, and
    /// <see cref="DockStyle.Fill"/> children (after subtracting <see cref="DockStyle.Left"/> and
    /// <see cref="DockStyle.Right"/> siblings) and synchronizes its docked height on resize.
    /// Avoids WinForms' classic <see cref="TableLayoutPanel"/> bug where an <c>AutoSize</c> row
    /// containing a wrapping <see cref="FlowLayoutPanel"/> latches to single-button column width.
    /// </summary>
    public sealed class AutoHeightPanel : Panel
    {
        private int _lastWidth;
        private bool _syncing;

        public AutoHeightPanel()
        {
            AutoSize = false;
        }

        private static bool UsesPreferredHeight(Control c) =>
            c.AutoSize || c is AutoHeightPanel or WrappingFlowPanel;

        public override Size GetPreferredSize(Size proposedSize)
        {
            int availW = proposedSize.Width;
            if (availW <= 0 || availW >= int.MaxValue / 2)
                availW = Width > 0 ? Width : 0;

            int innerW = availW > 0 ? Math.Max(1, availW - Padding.Horizontal) : 0;

            int topBottomH = 0;
            int sideW = 0;
            int fillAreaH = 0;

            foreach (Control c in Controls)
            {
                if (Visible && !c.Visible) continue;
                switch (c.Dock)
                {
                    case DockStyle.Top:
                    case DockStyle.Bottom:
                    {
                        var pref = c.GetPreferredSize(innerW > 0 ? new Size(innerW, 0) : Size.Empty);
                        int h = UsesPreferredHeight(c) ? pref.Height : c.Height;
                        topBottomH += h;
                        break;
                    }
                    case DockStyle.Left:
                    case DockStyle.Right:
                    {
                        var pref = c.GetPreferredSize(Size.Empty);
                        int w = UsesPreferredHeight(c) ? pref.Width : c.Width;
                        int h = UsesPreferredHeight(c) ? pref.Height : c.Height;
                        sideW += w;
                        fillAreaH = Math.Max(fillAreaH, h);
                        break;
                    }
                }
            }

            int fillW = innerW > 0 ? Math.Max(0, innerW - sideW) : 0;
            foreach (Control c in Controls)
            {
                if ((Visible && !c.Visible) || c.Dock != DockStyle.Fill) continue;
                if (innerW > 0 && fillW <= 0)
                {
                    // No horizontal space remains for the Fill control; avoid clamping width to 1px
                    // and turning wrapping children into a tall vertical tower.
                    continue;
                }
                if (UsesPreferredHeight(c))
                {
                    var pref = c.GetPreferredSize(fillW > 0 ? new Size(fillW, 0) : Size.Empty);
                    fillAreaH = Math.Max(fillAreaH, pref.Height);
                }
                else if (c is Label lbl)
                {
                    int h = Math.Max(lbl.MinimumSize.Height, lbl.GetPreferredSize(Size.Empty).Height);
                    fillAreaH = Math.Max(fillAreaH, h);
                }
                else
                {
                    fillAreaH = Math.Max(fillAreaH, Math.Max(c.MinimumSize.Height, c.Height));
                }
            }

            int totalH = topBottomH + fillAreaH + Padding.Vertical;
            int totalW = availW > 0 ? availW : Math.Max(1, sideW + Padding.Horizontal);
            return new Size(totalW, Math.Max(MinimumSize.Height, totalH));
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            SyncDockedHeight();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width > 0 && Width != _lastWidth)
            {
                _lastWidth = Width;
                SyncDockedHeight();
            }
        }

        private void SyncDockedHeight()
        {
            if (_syncing || Width <= 0 || Parent == null) return;
            if (Dock is not (DockStyle.Top or DockStyle.Bottom)) return;

            int desiredH = GetPreferredSize(new Size(Width, 0)).Height;
            if (desiredH > 0 && Math.Abs(desiredH - Height) > 1)
            {
                _syncing = true;
                try
                {
                    Height = desiredH;
                    Parent.PerformLayout();
                }
                finally
                {
                    _syncing = false;
                }
            }
        }
    }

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
