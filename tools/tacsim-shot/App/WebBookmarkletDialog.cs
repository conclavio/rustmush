using System.Diagnostics;
using System.Drawing;
using TacSimShot.Capture;
using TacSimShot.Catalog;

namespace TacSimShot.App;

/// <summary>
/// Dark-mode modal dialog for configuring and using the Microsoft Edge Web Bridge &amp; 1-click
/// Bookmarklet to capture live RustMUSH web client tabs with Svelte HUD &amp; panel state.
/// </summary>
public sealed class WebBookmarkletDialog : Form
{
    private readonly WebBridgeServer _bridge;
    private readonly Action _captureEdgeNow;
    private readonly Action<string>? _onTokenRotated;
    private readonly TextBox _txtBookmarklet;
    private readonly Label _lblFeedback;

    public WebBookmarkletDialog(WebBridgeServer bridge, Action captureEdgeNow, Action<string>? onTokenRotated = null)
    {
        _bridge = bridge;
        _captureEdgeNow = captureEdgeNow;
        _onTokenRotated = onTokenRotated;

        Text = "TacSim Shot — Microsoft Edge Web Bridge & Bookmarklet";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(680, 440);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 5
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // 0. Status banner
        var statusPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(12, 10, 12, 10),
            Margin = new Padding(0, 0, 0, 12)
        };
        statusPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, statusPanel.Width - 1, statusPanel.Height - 1);
        };
        var lblStatus = new Label
        {
            AutoSize = true,
            Font = DarkTheme.UiFontBold,
            ForeColor = _bridge.IsListening ? DarkTheme.Success : DarkTheme.Danger,
            Text = _bridge.IsListening
                ? $"● Web Bridge active on {_bridge.BaseUrl} (loopback only · Edge PNA/CORS enabled)"
                : $"✕ Web Bridge failed to start: {_bridge.StartupError}"
        };
        statusPanel.Controls.Add(lblStatus);

        // 1. Setup instructions
        var lblGuide = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(640, 0),
            ForeColor = DarkTheme.Text,
            Font = DarkTheme.UiFont,
            Margin = new Padding(2, 0, 2, 12),
            Text =
                "1. Click 'Open Drag-to-Favorites Page in Edge' below and drag the 📸 TacSim Shot button onto your Edge Favorites Bar (Ctrl+Shift+B).\n" +
                "2. Whenever you are viewing the RustMUSH web client in Edge, click that favorite to capture native-DPI viewport pixels + live Svelte HUD & panel feeds (window.__tacsimShotSnapshot) straight into your active Studio session.\n" +
                "3. You can also set Studio's Target dropdown to 'Edge (Web)' or 'Auto' and press your global capture hotkey."
        };

        // 2. Bookmarklet URI box
        var uriBox = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(10),
            Margin = new Padding(0, 0, 0, 10)
        };
        uriBox.Paint += (_, e) =>
        {
            using var pen = new Pen(DarkTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, uriBox.Width - 1, uriBox.Height - 1);
        };
        var uriLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        uriLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        uriLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        uriLayout.Controls.Add(new Label
        {
            Text = "BOOKMARKLET URL (for manual Edge Favorite creation)",
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        }, 0, 0);

        _txtBookmarklet = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.Bg,
            ForeColor = DarkTheme.Muted,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.MonoFont,
            Text = WebBridgeServer.BuildBookmarkletUri(_bridge.Port, _bridge.AuthToken)
        };
        uriLayout.Controls.Add(_txtBookmarklet, 0, 1);
        uriBox.Controls.Add(uriLayout);

        // 3. Feedback line
        _lblFeedback = new Label
        {
            AutoSize = true,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(2, 0, 2, 8),
            Text = "Loopback bridge never reads auth tokens, passwords, or session secrets."
        };

        // 4. Action buttons
        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0)
        };

        var btnOpenEdge = DarkTheme.MakeButton("Open Drag-to-Favorites Page in Edge", primary: true);
        btnOpenEdge.Enabled = _bridge.IsListening;
        btnOpenEdge.Click += (_, _) => OpenInstallPageInEdge();

        var btnCopy = DarkTheme.MakeButton("Copy Bookmarklet URL");
        btnCopy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(_txtBookmarklet.Text);
                _lblFeedback.ForeColor = DarkTheme.Success;
                _lblFeedback.Text = "Copied bookmarklet URI to clipboard. Paste it into an Edge Favorite URL field.";
            }
            catch (Exception ex)
            {
                _lblFeedback.ForeColor = DarkTheme.Danger;
                _lblFeedback.Text = $"Clipboard copy failed: {ex.Message}";
            }
        };

        var btnRotate = DarkTheme.MakeButton("Rotate Token");
        btnRotate.Click += (_, _) =>
        {
            string fresh = _bridge.RotateToken();
            _onTokenRotated?.Invoke(fresh);
            _txtBookmarklet.Text = WebBridgeServer.BuildBookmarkletUri(_bridge.Port, fresh);
            _lblFeedback.ForeColor = DarkTheme.Warning;
            _lblFeedback.Text = "Generated new bridge token. Update your Edge Favorite URL with the new bookmarklet.";
        };

        var btnCaptureNow = DarkTheme.MakeButton("Capture Edge Now");
        btnCaptureNow.Click += (_, _) =>
        {
            Close();
            _captureEdgeNow();
        };

        var btnClose = DarkTheme.MakeButton("Close", width: 84);
        btnClose.Click += (_, _) => Close();

        btnBar.Controls.AddRange([btnOpenEdge, btnCopy, btnRotate, btnCaptureNow, btnClose]);

        root.Controls.Add(statusPanel, 0, 0);
        root.Controls.Add(lblGuide, 0, 1);
        root.Controls.Add(uriBox, 0, 2);
        root.Controls.Add(_lblFeedback, 0, 3);
        root.Controls.Add(btnBar, 0, 4);

        Controls.Add(root);
        CancelButton = btnClose;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
    }

    private void OpenInstallPageInEdge()
    {
        try
        {
            string? edgeExe = WebCatalogRunner.FindEdgeExecutable();
            if (!string.IsNullOrEmpty(edgeExe))
            {
                Process.Start(new ProcessStartInfo(edgeExe, $"\"{_bridge.BookmarkletPageUrl}\"") { UseShellExecute = false });
            }
            else
            {
                Process.Start(new ProcessStartInfo(_bridge.BookmarkletPageUrl) { UseShellExecute = true });
            }
            _lblFeedback.ForeColor = DarkTheme.Success;
            _lblFeedback.Text = $"Opened {_bridge.BookmarkletPageUrl} in Microsoft Edge.";
        }
        catch (Exception ex)
        {
            _lblFeedback.ForeColor = DarkTheme.Danger;
            _lblFeedback.Text = $"Could not open Edge: {ex.Message}";
        }
    }
}
