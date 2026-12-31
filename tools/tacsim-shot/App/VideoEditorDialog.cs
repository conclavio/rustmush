using System.Drawing;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.App;

/// <summary>
/// In-Studio Video Scrubber, Trimmer, Keyframe Extractor, and Animated GIF Exporter
/// built directly on native Windows Media Foundation (IMFSourceReader) with zero external tools.
/// </summary>
public sealed class VideoEditorDialog : Form
{
    private readonly SessionStore _store;
    private readonly SessionShotEntry _sourceEntry;
    private readonly string _mp4Path;
    private readonly bool _enableOcr;

    private MediaFoundationVideoReader? _reader;
    private VideoMetadataSidecar? _sidecar;
    private Bitmap? _currentFrame;
    private double _currentTimeSec;
    private long _currentTimestampHns;
    private double _durationSec;
    private double _inSec;
    private double _outSec;

    private readonly PictureBox _picFrame;
    private readonly TrackBar _trackScrub;
    private readonly Panel _trimIndicator;
    private readonly Label _lblTime;
    private readonly Label _lblTimelineState;
    private readonly Label _lblStatus;
    private readonly Button _btnPlayPause;
    private readonly Button _btnBack;
    private readonly Button _btnFwd;
    private readonly Button _btnSetIn;
    private readonly Button _btnSetOut;
    private readonly Button _btnReset;
    private readonly Button _btnExtract;
    private readonly Button _btnTrimMp4;
    private readonly Button _btnExportGif;
    private readonly ComboBox _cmbGifFps;
    private readonly ComboBox _cmbGifWidth;
    private readonly System.Windows.Forms.Timer _playTimer;
    private bool _suppressTrackEvent;
    private bool _busy;

    public int? LastCreatedSequence { get; private set; }
    public bool SessionModified { get; private set; }

    public VideoEditorDialog(SessionStore store, SessionShotEntry sourceEntry, bool enableOcr = true)
    {
        _store = store;
        _sourceEntry = sourceEntry;
        _mp4Path = Path.Combine(store.OutputDirectory, sourceEntry.FileName);
        _enableOcr = enableOcr;

        Text = $"Video Scrubber, Trim & GIF Export — #{sourceEntry.Sequence:D3} {sourceEntry.InferredTitle}";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(DarkTheme.S(this, 1140), DarkTheme.S(this, 790));
        MinimumSize = new Size(DarkTheme.S(this, 860), DarkTheme.S(this, 600));
        StartPosition = FormStartPosition.CenterParent;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        KeyPreview = true;
        HandleCreated += (_, _) => DarkTheme.EnableDarkTitleBar(this);

        // Preview frame surface
        _picFrame = new PictureBox
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(7, 10, 16),
            SizeMode = PictureBoxSizeMode.Zoom
        };

        // Bottom controls stack
        var bottom = new Panel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = DarkTheme.Surface,
            Padding = new Padding(DarkTheme.S(this, 14), DarkTheme.S(this, 8), DarkTheme.S(this, 14), DarkTheme.S(this, 10))
        };
        bottom.Paint += (_, e) =>
        {
            using var p = new Pen(DarkTheme.Border);
            e.Graphics.DrawLine(p, 0, 0, bottom.Width, 0);
        };

        var stack = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 5 };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++)
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Row 0: Visual trim & timeline marker strip
        _trimIndicator = new Panel { Dock = DockStyle.Fill, Height = DarkTheme.S(this, 16), BackColor = DarkTheme.InputBg, Margin = new Padding(DarkTheme.S(this, 8), 0, DarkTheme.S(this, 8), DarkTheme.S(this, 2)) };
        _trimIndicator.Paint += OnPaintTrimIndicator;

        // Row 1: Scrub trackbar
        _trackScrub = new TrackBar
        {
            Dock = DockStyle.Fill,
            Minimum = 0,
            Maximum = 1000,
            TickStyle = TickStyle.None,
            BackColor = DarkTheme.Surface,
            Margin = new Padding(0, 0, 0, DarkTheme.S(this, 2))
        };
        _trackScrub.ValueChanged += (_, _) =>
        {
            if (_suppressTrackEvent || _busy || _durationSec <= 0) return;
            SeekAndRender(_durationSec * _trackScrub.Value / 1000.0);
        };

        // Row 2: Transport + In/Out markers + Timestamp & StateTimeline label
        var transportFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        _btnPlayPause = DarkTheme.MakeScaledButton(this, "▶ Play", primary: true);
        _btnPlayPause.Click += (_, _) => TogglePlayback();

        _btnBack = DarkTheme.MakeScaledButton(this, "← -1f");
        _btnBack.Click += (_, _) => StepFrame(-1);
        _btnFwd = DarkTheme.MakeScaledButton(this, "+1f →");
        _btnFwd.Click += (_, _) => StepFrame(+1);

        _btnSetIn = DarkTheme.MakeScaledButton(this, "Set In [");
        _btnSetIn.Click += (_, _) =>
        {
            _inSec = Math.Min(_currentTimeSec, Math.Max(0, _outSec - 0.1));
            _trimIndicator.Invalidate();
            UpdateTimeLabels();
        };
        _btnSetOut = DarkTheme.MakeScaledButton(this, "Set Out ]");
        _btnSetOut.Click += (_, _) =>
        {
            _outSec = Math.Max(_currentTimeSec, Math.Min(_durationSec, _inSec + 0.1));
            _trimIndicator.Invalidate();
            UpdateTimeLabels();
        };
        _btnReset = DarkTheme.MakeScaledButton(this, "Reset Trim");
        _btnReset.Click += (_, _) =>
        {
            _inSec = 0;
            _outSec = _durationSec;
            _trimIndicator.Invalidate();
            UpdateTimeLabels();
        };

        _lblTime = new Label
        {
            AutoSize = true,
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.MonoFont,
            Margin = new Padding(12, 8, 8, 0),
            Text = "00:00.00 / 00:00.00"
        };
        _lblTimelineState = new Label
        {
            AutoSize = true,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            Margin = new Padding(6, 9, 0, 0),
            Text = string.Empty
        };

        transportFlow.Controls.AddRange([_btnPlayPause, _btnBack, _btnFwd, _btnSetIn, _btnSetOut, _btnReset, _lblTime, _lblTimelineState]);

        // Row 3: Export / Extract actions
        var actionFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, DarkTheme.S(this, 6), 0, DarkTheme.S(this, 2)) };
        _btnExtract = DarkTheme.MakeScaledButton(this, "📸 Extract Frame as PNG Shot", primary: true);
        _btnExtract.Click += async (_, _) => await ExtractCurrentFrameAsync();

        _btnTrimMp4 = DarkTheme.MakeScaledButton(this, "✂ Save Trimmed MP4 to Session");
        _btnTrimMp4.Click += async (_, _) => await SaveTrimmedMp4Async();

        var lblGif = new Label { Text = "GIF:", UseMnemonic = false, ForeColor = DarkTheme.Muted, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(DarkTheme.S(this, 12), DarkTheme.S(this, 8), DarkTheme.S(this, 4), 0) };
        _cmbGifFps = MakeSmallCombo(["8 fps", "10 fps", "12 fps", "15 fps"], 1, DarkTheme.S(this, 86));
        _cmbGifWidth = MakeSmallCombo(["640px", "800px", "960px", "1280px"], 2, DarkTheme.S(this, 96));

        _btnExportGif = DarkTheme.MakeScaledButton(this, "🎞 Export Animated GIF...");
        _btnExportGif.Click += async (_, _) => await ExportGifAsync();

        actionFlow.Controls.AddRange([_btnExtract, _btnTrimMp4, lblGif, _cmbGifFps, _cmbGifWidth, _btnExportGif]);

        // Row 4: Status message
        _lblStatus = new Label
        {
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            AutoSize = true,
            MinimumSize = new Size(0, DarkTheme.S(this, 22)),
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallBold,
            Margin = new Padding(DarkTheme.S(this, 4), DarkTheme.S(this, 4), DarkTheme.S(this, 4), 0),
            Text = "Space: Play/Pause · Left/Right: Step frame · [ / ]: Set In/Out trim points"
        };

        stack.Controls.Add(_trimIndicator, 0, 0);
        stack.Controls.Add(_trackScrub, 0, 1);
        stack.Controls.Add(transportFlow, 0, 2);
        stack.Controls.Add(actionFlow, 0, 3);
        stack.Controls.Add(_lblStatus, 0, 4);
        bottom.Controls.Add(stack);

        Controls.Add(_picFrame);
        Controls.Add(bottom);

        _playTimer = new System.Windows.Forms.Timer { Interval = 80 };
        _playTimer.Tick += (_, _) => OnPlayTick();

        Load += (_, _) =>
        {
            DarkTheme.FitAndCenterDialog(this, logicalWidth: 1140, logicalHeight: 790, minLogicalWidth: 860, minLogicalHeight: 600);
            InitializeReader();
        };
        KeyDown += OnEditorKeyDown;
    }

    private void InitializeReader()
    {
        try
        {
            _reader = new MediaFoundationVideoReader(_mp4Path);
            _sidecar = VideoTrimService.TryReadSidecar(_store.OutputDirectory, _sourceEntry);
            _durationSec = _reader.DurationSeconds > 0.05
                ? _reader.DurationSeconds
                : (_sourceEntry.DurationSeconds ?? 1.0);
            _playTimer.Interval = Math.Clamp((int)Math.Round(1000.0 / Math.Clamp(_reader.Fps, 5.0, 30.0)), 33, 200);
            _inSec = 0;
            _outSec = _durationSec;
            SeekAndRender(0);
        }
        catch (Exception ex)
        {
            _lblStatus.ForeColor = DarkTheme.Danger;
            _lblStatus.Text = $"Could not open MP4 via Media Foundation: {ex.Message}";
        }
    }

    private void RenderDecodedFrame(DecodedVideoFrame decoded)
    {
        var old = _currentFrame;
        _currentFrame = new Bitmap(decoded.Bitmap);
        _picFrame.Image = _currentFrame;
        old?.Dispose();
        _currentTimeSec = decoded.TimeSeconds;
        _currentTimestampHns = decoded.TimestampHns;

        _suppressTrackEvent = true;
        if (_durationSec > 0)
            _trackScrub.Value = Math.Clamp((int)Math.Round(_currentTimeSec / _durationSec * 1000.0), 0, 1000);
        _suppressTrackEvent = false;

        _trimIndicator.Invalidate();
        UpdateTimeLabels();
    }

    private void SeekAndRender(double timeSec)
    {
        if (_reader == null || _busy) return;
        _currentTimeSec = Math.Clamp(timeSec, 0, Math.Max(0, _durationSec));
        try
        {
            using var decoded = _reader.ReadFrameAt(_currentTimeSec);
            if (decoded != null)
            {
                RenderDecodedFrame(decoded);
                return;
            }
        }
        catch { }

        _suppressTrackEvent = true;
        if (_durationSec > 0)
            _trackScrub.Value = Math.Clamp((int)Math.Round(_currentTimeSec / _durationSec * 1000.0), 0, 1000);
        _suppressTrackEvent = false;

        _trimIndicator.Invalidate();
        UpdateTimeLabels();
    }

    private void UpdateTimeLabels()
    {
        _lblTime.Text = $"{_currentTimeSec:0.00}s / {_durationSec:0.00}s  [Trim: {_inSec:0.00}s – {_outSec:0.00}s]";
        var sample = VideoTrimService.FindNearestSample(_sidecar?.StateTimeline, _currentTimeSec);
        if (sample != null)
        {
            string modals = sample.OpenModals.Count > 0 ? $" · Modals: {string.Join(", ", sample.OpenModals)}" : string.Empty;
            _lblTimelineState.Text = $"Timeline @{sample.OffsetSeconds:0.0}s: {sample.Location ?? sample.RoomId ?? "live"}{modals}";
        }
        else
        {
            _lblTimelineState.Text = string.Empty;
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UseWaitCursor = busy;
        _trackScrub.Enabled = !busy;
        _btnPlayPause.Enabled = !busy;
        _btnBack.Enabled = !busy;
        _btnFwd.Enabled = !busy;
        _btnSetIn.Enabled = !busy;
        _btnSetOut.Enabled = !busy;
        _btnReset.Enabled = !busy;
        _btnExtract.Enabled = !busy;
        _btnTrimMp4.Enabled = !busy;
        _btnExportGif.Enabled = !busy;
        _cmbGifFps.Enabled = !busy;
        _cmbGifWidth.Enabled = !busy;
    }

    private void TogglePlayback()
    {
        if (_busy || _reader == null) return;
        if (_playTimer.Enabled)
        {
            _playTimer.Stop();
            _btnPlayPause.Text = "▶ Play";
        }
        else
        {
            if (_currentTimeSec >= _outSec - 0.05)
                SeekAndRender(_inSec);
            _playTimer.Start();
            _btnPlayPause.Text = "⏸ Pause";
        }
    }

    private void OnPlayTick()
    {
        if (_busy || _reader == null)
        {
            _playTimer.Stop();
            _btnPlayPause.Text = "▶ Play";
            return;
        }

        try
        {
            using var next = _reader.ReadNextFrameAfter(_currentTimestampHns);
            if (next == null || next.TimeSeconds > _outSec + 0.005)
            {
                _playTimer.Stop();
                _btnPlayPause.Text = "▶ Play";
                return;
            }
            RenderDecodedFrame(next);
            if (next.TimeSeconds >= _outSec)
            {
                _playTimer.Stop();
                _btnPlayPause.Text = "▶ Play";
            }
        }
        catch
        {
            _playTimer.Stop();
            _btnPlayPause.Text = "▶ Play";
        }
    }

    private void StepFrame(int delta)
    {
        if (_busy || _reader == null) return;
        _playTimer.Stop();
        _btnPlayPause.Text = "▶ Play";
        try
        {
            using var decoded = delta >= 0
                ? _reader.ReadNextFrameAfter(_currentTimestampHns)
                : _reader.ReadFrameBefore(_currentTimestampHns);
            if (decoded != null)
                RenderDecodedFrame(decoded);
        }
        catch { }
    }

    private async Task ExtractCurrentFrameAsync()
    {
        if (_busy || _currentFrame == null) return;
        _playTimer.Stop();
        _btnPlayPause.Text = "▶ Play";
        SetBusy(true);
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = "Extracting frame with nearest HUD/panel snapshot & OCR into session...";

        try
        {
            using var clone = new Bitmap(_currentFrame);
            double t = _currentTimeSec;
            var shot = await Task.Run(() => VideoTrimService.ExtractFrameAsShotAsync(_store, _sourceEntry, clone, t, _enableOcr));
            if (IsDisposed) return;
            SessionModified = true;
            LastCreatedSequence = shot.Entry.Sequence;
            _lblStatus.ForeColor = DarkTheme.Success;
            _lblStatus.Text = $"Extracted PNG shot #{shot.Entry.Sequence:D3} ({shot.Entry.FileName}) into session!";
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Extract failed: {ex.Message}";
            }
        }
        finally
        {
            if (!IsDisposed) SetBusy(false);
        }
    }

    private async Task SaveTrimmedMp4Async()
    {
        if (_busy) return;
        if (_outSec - _inSec < 0.1)
        {
            _lblStatus.ForeColor = DarkTheme.Warning;
            _lblStatus.Text = "Trim range must be at least 0.1 seconds.";
            return;
        }
        _playTimer.Stop();
        _btnPlayPause.Text = "▶ Play";
        SetBusy(true);
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = $"Encoding trimmed MP4 ({_inSec:0.0}s–{_outSec:0.0}s)...";

        try
        {
            double s = _inSec, e = _outSec;
            var completed = await Task.Run(() => VideoTrimService.TrimIntoSession(_store, _sourceEntry, s, e));
            if (IsDisposed) return;
            SessionModified = true;
            LastCreatedSequence = completed.Entry.Sequence;
            _lblStatus.ForeColor = DarkTheme.Success;
            _lblStatus.Text = $"Saved trimmed MP4 #{completed.Entry.Sequence:D3} ({completed.Entry.DurationSeconds:0.0}s) in {completed.FinalizeMs}ms!";
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"Trim failed: {ex.Message}";
            }
        }
        finally
        {
            if (!IsDisposed) SetBusy(false);
        }
    }

    private async Task ExportGifAsync()
    {
        if (_busy) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Looping Animated GIF",
            Filter = "Animated GIF (*.gif)|*.gif",
            FileName = $"{Path.GetFileNameWithoutExtension(_sourceEntry.FileName)}.gif"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        int fps = _cmbGifFps.SelectedIndex switch { 0 => 8, 1 => 10, 2 => 12, _ => 15 };
        int maxW = _cmbGifWidth.SelectedIndex switch { 0 => 640, 1 => 800, 2 => 960, _ => 1280 };

        _playTimer.Stop();
        _btnPlayPause.Text = "▶ Play";
        SetBusy(true);
        _lblStatus.ForeColor = DarkTheme.Accent;
        _lblStatus.Text = $"Encoding animated GIF ({_inSec:0.0}s–{_outSec:0.0}s @ {fps} fps, max {maxW}px)...";

        try
        {
            double s = _inSec, e = _outSec;
            string dest = sfd.FileName;
            int frames = await Task.Run(() => VideoTrimService.ExportAnimatedGif(_mp4Path, dest, s, e, fps, maxW));
            if (IsDisposed) return;
            long kb = new FileInfo(dest).Length / 1024;
            _lblStatus.ForeColor = DarkTheme.Success;
            _lblStatus.Text = $"Exported animated GIF ({frames} frames, {kb:N0} KB) -> {Path.GetFileName(dest)}";
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _lblStatus.ForeColor = DarkTheme.Danger;
                _lblStatus.Text = $"GIF export failed: {ex.Message}";
            }
        }
        finally
        {
            if (!IsDisposed) SetBusy(false);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            _lblStatus.ForeColor = DarkTheme.Warning;
            _lblStatus.Text = "Wait for the current export/extract operation to finish before closing.";
            return;
        }
        base.OnFormClosing(e);
    }

    private void OnPaintTrimIndicator(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = _trimIndicator.Width;
        int h = _trimIndicator.Height;
        if (_durationSec <= 0 || w <= 4) return;

        float xIn = (float)(_inSec / _durationSec * w);
        float xOut = (float)(_outSec / _durationSec * w);
        using (var selBr = new SolidBrush(Color.FromArgb(90, DarkTheme.Accent)))
            g.FillRectangle(selBr, xIn, 2, Math.Max(2, xOut - xIn), h - 4);

        // Draw state-timeline transition ticks in emerald
        if (_sidecar?.StateTimeline != null)
        {
            using var tickPen = new Pen(DarkTheme.Success, 2f);
            foreach (var sample in _sidecar.StateTimeline)
            {
                float tx = (float)(Math.Clamp(sample.OffsetSeconds / _durationSec, 0, 1) * w);
                g.DrawLine(tickPen, tx, 1, tx, h - 1);
            }
        }

        // Playhead line
        float xCur = (float)(_currentTimeSec / _durationSec * w);
        using var curPen = new Pen(DarkTheme.Warning, 2f);
        g.DrawLine(curPen, xCur, 0, xCur, h);
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_busy)
        {
            e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Escape) Close();
        else if (e.KeyCode == Keys.Space) { TogglePlayback(); e.Handled = true; }
        else if (e.KeyCode == Keys.Left) { StepFrame(-1); e.Handled = true; }
        else if (e.KeyCode == Keys.Right) { StepFrame(+1); e.Handled = true; }
        else if (e.KeyCode == Keys.OemOpenBrackets) { _inSec = Math.Min(_currentTimeSec, Math.Max(0, _outSec - 0.1)); _trimIndicator.Invalidate(); UpdateTimeLabels(); }
        else if (e.KeyCode == Keys.OemCloseBrackets) { _outSec = Math.Max(_currentTimeSec, Math.Min(_durationSec, _inSec + 0.1)); _trimIndicator.Invalidate(); UpdateTimeLabels(); }
    }

    private static ComboBox MakeSmallCombo(string[] items, int defaultIndex, int width)
    {
        var c = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = width,
            Margin = new Padding(2, 4, 4, 0)
        };
        c.Items.AddRange(items);
        c.SelectedIndex = defaultIndex;
        return c;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _playTimer.Stop();
            _playTimer.Dispose();
            _currentFrame?.Dispose();
            _reader?.Dispose();
        }
        base.Dispose(disposing);
    }
}
