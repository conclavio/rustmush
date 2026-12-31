using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Text.Json;

namespace TacSimShot.Catalog;

/// <summary>
/// Pure native Windows C# renderer for <c>mush-net-ssh</c> TUI <c>cells.json</c> buffers.
/// Matches Windows Terminal's 16-color + xterm-256 + 24-bit RGB palette (identical to
/// <c>web/screens/terminal.mjs</c>) with zero Chromium / Playwright dependency.
/// </summary>
public static class TerminalCellRenderer
{
    private const int CellWidthPx = 10;
    private const int CellHeightPx = 20;

    private static readonly Dictionary<string, Color> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Black"] = Color.FromArgb(0x0C, 0x0C, 0x0C),
        ["Red"] = Color.FromArgb(0xC5, 0x0F, 0x1F),
        ["Green"] = Color.FromArgb(0x13, 0xA1, 0x0E),
        ["Yellow"] = Color.FromArgb(0xC1, 0x9C, 0x00),
        ["Blue"] = Color.FromArgb(0x00, 0x37, 0xDA),
        ["Magenta"] = Color.FromArgb(0x88, 0x17, 0x98),
        ["Cyan"] = Color.FromArgb(0x3A, 0x96, 0xDD),
        ["Gray"] = Color.FromArgb(0xCC, 0xCC, 0xCC),
        ["DarkGray"] = Color.FromArgb(0x76, 0x76, 0x76),
        ["LightRed"] = Color.FromArgb(0xE7, 0x48, 0x56),
        ["LightGreen"] = Color.FromArgb(0x16, 0xC6, 0x0C),
        ["LightYellow"] = Color.FromArgb(0xF9, 0xF1, 0xA5),
        ["LightBlue"] = Color.FromArgb(0x3B, 0x78, 0xFF),
        ["LightMagenta"] = Color.FromArgb(0xB4, 0x00, 0x9E),
        ["LightCyan"] = Color.FromArgb(0x61, 0xD6, 0xD6),
        ["White"] = Color.FromArgb(0xF2, 0xF2, 0xF2)
    };

    private static readonly Color[] Ansi16 =
    [
        NamedColors["Black"], NamedColors["Red"], NamedColors["Green"], NamedColors["Yellow"],
        NamedColors["Blue"], NamedColors["Magenta"], NamedColors["Cyan"], NamedColors["Gray"],
        NamedColors["DarkGray"], NamedColors["LightRed"], NamedColors["LightGreen"], NamedColors["LightYellow"],
        NamedColors["LightBlue"], NamedColors["LightMagenta"], NamedColors["LightCyan"], NamedColors["White"]
    ];

    private static readonly Color DefaultBg = NamedColors["Black"];
    private static readonly Color DefaultFg = NamedColors["Gray"];

    private static readonly string PreferredFontFamily = ResolveMonospaceFont();

    private static string ResolveMonospaceFont()
    {
        using var col = new InstalledFontCollection();
        var available = new HashSet<string>(col.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in new[] { "Cascadia Mono", "Cascadia Code", "Consolas", "DejaVu Sans Mono", "Courier New" })
        {
            if (available.Contains(candidate)) return candidate;
        }
        return FontFamily.GenericMonospace.Name;
    }

    public static Color ResolveColor(string? spec, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(spec) || spec.Equals("Reset", StringComparison.OrdinalIgnoreCase))
            return fallback;

        if (NamedColors.TryGetValue(spec, out var named))
            return named;

        if (spec.StartsWith('#') && spec.Length == 7
            && int.TryParse(spec.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int r)
            && int.TryParse(spec.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int g)
            && int.TryParse(spec.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b))
        {
            return Color.FromArgb(r, g, b);
        }

        if (int.TryParse(spec, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0 && idx <= 255)
        {
            if (idx < 16) return Ansi16[idx];
            if (idx >= 232)
            {
                int gray = 8 + 10 * (idx - 232);
                return Color.FromArgb(gray, gray, gray);
            }
            int c = idx - 16;
            int cr = c / 36;
            int cg = (c / 6) % 6;
            int cb = c % 6;
            return Color.FromArgb(
                cr == 0 ? 0 : 55 + 40 * cr,
                cg == 0 ? 0 : 55 + 40 * cg,
                cb == 0 ? 0 : 55 + 40 * cb);
        }

        return fallback;
    }

    public static (int PixelWidth, int PixelHeight) RenderScreenToPng(JsonElement screenRow, string outputPngPath)
    {
        int cols = screenRow.TryGetProperty("width", out var wEl) ? Math.Max(1, wEl.GetInt32()) : 120;
        int rows = screenRow.TryGetProperty("height", out var hEl) ? Math.Max(1, hEl.GetInt32()) : 36;
        int pxW = cols * CellWidthPx;
        int pxH = rows * CellHeightPx;

        using var bmp = new Bitmap(pxW, pxH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(DefaultBg);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.SmoothingMode = SmoothingMode.None;

        float fontSizePx = 15.2f;
        using var fontRegular = new Font(PreferredFontFamily, fontSizePx, FontStyle.Regular, GraphicsUnit.Pixel);
        using var fontBold = new Font(PreferredFontFamily, fontSizePx, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fontItalic = new Font(PreferredFontFamily, fontSizePx, FontStyle.Italic, GraphicsUnit.Pixel);
        using var fontBoldItalic = new Font(PreferredFontFamily, fontSizePx, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel);
        using var format = StringFormat.GenericTypographic;
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;

        // Pass 1: Cell backgrounds
        if (screenRow.TryGetProperty("rows", out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Array)
        {
            int y = 0;
            foreach (var lineRuns in rowsEl.EnumerateArray())
            {
                if (y >= rows) break;
                foreach (var run in lineRuns.EnumerateArray())
                {
                    if (run.GetArrayLength() < 5) continue;
                    int x = run[0].GetInt32();
                    string text = run[1].GetString() ?? string.Empty;
                    Color fg = ResolveColor(run[2].GetString(), DefaultFg);
                    Color bg = ResolveColor(run[3].GetString(), DefaultBg);
                    string styles = run[4].GetString() ?? string.Empty;
                    if (styles.Contains('r')) (fg, bg) = (bg, fg);

                    if (bg != DefaultBg)
                    {
                        int spanCells = Math.Max(1, text.Length);
                        using var brush = new SolidBrush(bg);
                        g.FillRectangle(brush, x * CellWidthPx, y * CellHeightPx, spanCells * CellWidthPx, CellHeightPx);
                    }
                }
                y++;
            }
        }

        // Optional dashed Kitty pixel graphics frame (behind foreground glyphs)
        if (screenRow.TryGetProperty("picture", out var picEl) && picEl.ValueKind == JsonValueKind.Array && picEl.GetArrayLength() == 4)
        {
            int px = picEl[0].GetInt32() * CellWidthPx;
            int py = picEl[1].GetInt32() * CellHeightPx;
            int pw = picEl[2].GetInt32() * CellWidthPx;
            int ph = picEl[3].GetInt32() * CellHeightPx;
            using var pen = new Pen(Color.FromArgb(0x76, 0x76, 0x76), 1f) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, px + 0.5f, py + 0.5f, Math.Max(1, pw - 1), Math.Max(1, ph - 1));
            using var lblBrush = new SolidBrush(Color.FromArgb(0x76, 0x76, 0x76));
            using var centerFmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("pixel graphics (drawn by w11term / kitty)", fontRegular, lblBrush, new RectangleF(px, py, pw, ph), centerFmt);
        }

        // Optional cursor bar
        if (screenRow.TryGetProperty("cursor", out var curEl) && curEl.ValueKind == JsonValueKind.Array && curEl.GetArrayLength() == 2)
        {
            int cx = curEl[0].GetInt32() * CellWidthPx;
            int cy = curEl[1].GetInt32() * CellHeightPx;
            using var curBrush = new SolidBrush(DefaultFg);
            g.FillRectangle(curBrush, cx, cy, 2, CellHeightPx);
        }

        // Pass 2: Foreground text glyphs
        if (screenRow.TryGetProperty("rows", out var rowsEl2) && rowsEl2.ValueKind == JsonValueKind.Array)
        {
            int y = 0;
            foreach (var lineRuns in rowsEl2.EnumerateArray())
            {
                if (y >= rows) break;
                foreach (var run in lineRuns.EnumerateArray())
                {
                    if (run.GetArrayLength() < 5) continue;
                    int x = run[0].GetInt32();
                    string text = run[1].GetString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    Color fg = ResolveColor(run[2].GetString(), DefaultFg);
                    Color bg = ResolveColor(run[3].GetString(), DefaultBg);
                    string styles = run[4].GetString() ?? string.Empty;
                    if (styles.Contains('r')) (fg, bg) = (bg, fg);
                    if (styles.Contains('d'))
                    {
                        // 60% fg + 40% bg dim blend (matches terminal.mjs color-mix)
                        fg = Color.FromArgb(
                            (int)(fg.R * 0.6 + bg.R * 0.4),
                            (int)(fg.G * 0.6 + bg.G * 0.4),
                            (int)(fg.B * 0.6 + bg.B * 0.4));
                    }

                    bool bold = styles.Contains('b');
                    bool italic = styles.Contains('i');
                    Font f = (bold, italic) switch
                    {
                        (true, true) => fontBoldItalic,
                        (true, false) => fontBold,
                        (false, true) => fontItalic,
                        _ => fontRegular
                    };

                    float drawX = x * CellWidthPx;
                    float drawY = y * CellHeightPx + 1f;
                    using var brush = new SolidBrush(fg);
                    g.DrawString(text, f, brush, drawX, drawY, format);

                    if (styles.Contains('u'))
                    {
                        using var uPen = new Pen(fg, 1f);
                        g.DrawLine(uPen, drawX, (y + 1) * CellHeightPx - 2, drawX + text.Length * CellWidthPx, (y + 1) * CellHeightPx - 2);
                    }
                }
                y++;
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPngPath))!);
        bmp.Save(outputPngPath, ImageFormat.Png);
        return (pxW, pxH);
    }
}
