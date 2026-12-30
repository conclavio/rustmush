using System.ComponentModel;
using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacSimShot.Models;
using TacSimShot.Png;

namespace TacSimShot.App;

/// <summary>
/// Right-hand dark-mode tabbed metadata inspector reading live embedded PNG iTXt chunks:
/// Overview (with editable Title &amp; Design Note persisted directly into the PNG),
/// Client Panels browser (tacsim.panels), HUD State (tacsim.hud), Vision &amp; OCR (tacsim.vision),
/// and Raw PNG Chunks (with export).
/// </summary>
public sealed class MetadataInspectorControl : UserControl
{
    private readonly List<Button> _tabButtons = new();
    private readonly List<Panel> _tabPages = new();
    private int _activeTabIndex;

    // Overview controls
    private readonly TextBox _txtTitle;
    private readonly Label _lblNoteHdr;
    private readonly TextBox _txtDesignNote;
    private readonly Button _btnSaveNote;
    private readonly Label _lblSaveStatus;
    private readonly RichTextBox _rtbOverview;

    // Panels browser controls
    private readonly TextBox _txtPanelFilter;
    private readonly ListBox _lstPanelKeys;
    private readonly RichTextBox _rtbPanelJson;
    private readonly Button _btnCopyPanel;

    // HUD, Vision, Markup, Raw Chunks controls
    private readonly RichTextBox _rtbHud;
    private readonly RichTextBox _rtbVision;
    private readonly ListBox _lstMarkup;
    private readonly ComboBox _cmbMarkupSeverity;
    private readonly TextBox _txtMarkupLabel;
    private readonly RichTextBox _txtMarkupNote;
    private readonly Button _btnSaveMarkupItem;
    private readonly Button _btnDeleteMarkupItem;
    private readonly Button _btnClearMarkup;
    private AnnotationsChunk _currentMarkup = new();
    private bool _suppressMarkupEvents;
    private string? _editingMarkupId;
    private int _loadedMarkupSeverity = -1;
    private string _loadedMarkupLabel = string.Empty;
    private string _loadedMarkupNote = string.Empty;
    private bool _flushingMarkup;
    private readonly ListBox _lstChunks;
    private readonly RichTextBox _rtbRawChunk;
    private readonly Button _btnExportChunks;

    public event Action<AnnotationsChunk>? CanvasAnnotationsEdited;
    public event Action<string?>? CanvasAnnotationSelected;

    private string? _currentPngPath;
    private SessionShotEntry? _currentEntry;
    private Dictionary<string, PngTextChunk> _chunks = new();
    private readonly List<(string Key, string Label, string JsonText)> _panelEntries = new();

    // Title and note as they were loaded or last saved, and the texts that could not be saved, by PNG path
    private string _loadedTitle = string.Empty;
    private string _loadedNote = string.Empty;
    private readonly Dictionary<string, (string Title, string Note)> _notSaved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Saves title and note of the shot with this PNG and number, and tells whether that worked.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<string, int, string, string?, bool>? AnnotationSaver { get; set; }

    /// <summary>The owner pressed the save button and the text is saved.</summary>
    public event Action? AnnotationSaved;
    public event Action<string>? ExportChunksRequested;

    public MetadataInspectorControl()
    {
        BackColor = DarkTheme.Surface;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        Dock = DockStyle.Fill;

        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // Sleek dark-mode segmented tab header (no white WinForms TabControl chrome!)
        var tabBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Height = DarkTheme.S(this, 42),
            ColumnCount = 6,
            RowCount = 1,
            BackColor = DarkTheme.Bg,
            Padding = new Padding(DarkTheme.S(this, 4), DarkTheme.S(this, 5), DarkTheme.S(this, 4), DarkTheme.S(this, 5))
        };
        float[] tabWidths = [19f, 16f, 13f, 16f, 18f, 18f];
        foreach (float w in tabWidths)
            tabBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, w));

        string[] tabLabels = ["Overview", "Panels", "HUD", "Vision", "Markup", "Chunks"];
        for (int i = 0; i < tabLabels.Length; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Text = tabLabels[i],
                UseMnemonic = false,
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                Font = DarkTheme.SmallFont,
                Height = 30,
                Padding = new Padding(0),
                Margin = new Padding(1, 0, 1, 0),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.Click += (_, _) => SelectTab(idx);
            _tabButtons.Add(btn);
            tabBar.Controls.Add(btn, i, 0);
        }

        var pageHost = new Panel { Dock = DockStyle.Fill, BackColor = DarkTheme.Surface };

        // --- TAB 0: Overview ---
        var tabOverview = CreatePagePanel();
        var ovLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        ovLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ovLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ovLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ovLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ovLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var lblTitleHdr = new Label { Text = "SHOT TITLE", ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        _txtTitle = DarkTheme.MakeTextBox("Inferred screenshot title");
        _txtTitle.Dock = DockStyle.Fill;
        _txtTitle.Margin = new Padding(0, 0, 0, 10);

        var noteHeaderRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 4) };
        noteHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        noteHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _lblNoteHdr = new Label { Text = "DESIGN NOTE (saved in PNG tacsim.meta)", ForeColor = DarkTheme.Accent, Font = DarkTheme.SmallBold, AutoSize = true, Anchor = AnchorStyles.Left };
        _lblSaveStatus = new Label { Text = string.Empty, ForeColor = DarkTheme.Success, Font = DarkTheme.SmallBold, AutoSize = true, Anchor = AnchorStyles.Right };
        noteHeaderRow.Controls.Add(_lblNoteHdr, 0, 0);
        noteHeaderRow.Controls.Add(_lblSaveStatus, 1, 0);

        var noteBoxRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Margin = new Padding(0, 0, 0, 10) };
        _txtDesignNote = DarkTheme.MakeTextBox("Jot design critique, clutter notes, or redesign goals...");
        _txtDesignNote.Multiline = true;
        _txtDesignNote.Height = DarkTheme.S(this, 78);
        _txtDesignNote.Dock = DockStyle.Fill;
        _txtDesignNote.ScrollBars = ScrollBars.Vertical;

        var saveBar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, DarkTheme.S(this, 6), 0, 0) };
        _btnSaveNote = DarkTheme.MakeScaledButton(this, "Save Title & Note to PNG", primary: true, minLogicalHeight: 32);
        _btnSaveNote.Enabled = false;
        _btnSaveNote.Click += (_, _) =>
        {
            if (_currentEntry == null) return;
            bool saved = SaveText();
            if (saved) AnnotationSaved?.Invoke();
            ShowSaveStatus(saved);
        };
        saveBar.Controls.Add(_btnSaveNote);
        noteBoxRow.Controls.Add(_txtDesignNote, 0, 0);
        noteBoxRow.Controls.Add(saveBar, 0, 1);

        _rtbOverview = MakeCodeBox(DarkTheme.UiFont, wordWrap: true);

        ovLayout.Controls.Add(lblTitleHdr, 0, 0);
        ovLayout.Controls.Add(_txtTitle, 0, 1);
        ovLayout.Controls.Add(noteHeaderRow, 0, 2);
        ovLayout.Controls.Add(noteBoxRow, 0, 3);
        ovLayout.Controls.Add(_rtbOverview, 0, 4);
        tabOverview.Controls.Add(ovLayout);

        // --- TAB 1: Client Panels (tacsim.panels) ---
        var tabPanels = CreatePagePanel();
        var panelSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            BackColor = DarkTheme.Border
        };
        panelSplit.Panel1.BackColor = DarkTheme.Surface;
        panelSplit.Panel2.BackColor = DarkTheme.Surface;
        bool panelSplitSized = false;
        panelSplit.Layout += (_, _) =>
        {
            if (!panelSplitSized && panelSplit.Height > 200)
            {
                panelSplitSized = true;
                panelSplit.SplitterDistance = Math.Clamp(230, 90, panelSplit.Height - 100);
            }
        };

        var panelTop = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        panelTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panelTop.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panelTop.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panelTop.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _txtPanelFilter = DarkTheme.MakeTextBox("Filter panels (quests, room, trade, sky, marks)...");
        _txtPanelFilter.Dock = DockStyle.Fill;
        _txtPanelFilter.Margin = new Padding(0, 2, 6, 6);
        _txtPanelFilter.TextChanged += (_, _) => PopulatePanelList();

        _btnCopyPanel = DarkTheme.MakeButton("Copy JSON");
        _btnCopyPanel.Margin = new Padding(0, 0, 0, 6);
        _btnCopyPanel.Click += (_, _) =>
        {
            if (_rtbPanelJson != null && !string.IsNullOrEmpty(_rtbPanelJson.Text))
                Clipboard.SetText(_rtbPanelJson.Text);
        };

        _lstPanelKeys = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.MonoFont,
            IntegralHeight = false
        };
        _lstPanelKeys.SelectedIndexChanged += (_, _) => ShowSelectedPanelJson();

        panelTop.Controls.Add(_txtPanelFilter, 0, 0);
        panelTop.Controls.Add(_btnCopyPanel, 1, 0);
        panelTop.Controls.Add(_lstPanelKeys, 0, 1);
        panelTop.SetColumnSpan(_lstPanelKeys, 2);
        panelSplit.Panel1.Controls.Add(panelTop);

        _rtbPanelJson = MakeCodeBox(DarkTheme.MonoFont, wordWrap: false);
        panelSplit.Panel2.Controls.Add(_rtbPanelJson);
        tabPanels.Controls.Add(panelSplit);

        // --- TAB 2: HUD State ---
        var tabHud = CreatePagePanel();
        _rtbHud = MakeCodeBox(DarkTheme.MonoFont, wordWrap: false);
        tabHud.Controls.Add(_rtbHud);

        // --- TAB 3: Vision & OCR ---
        var tabVision = CreatePagePanel();
        _rtbVision = MakeCodeBox(DarkTheme.MonoFont, wordWrap: true);
        tabVision.Controls.Add(_rtbVision);

        // --- TAB 4: Non-Destructive Canvas Markup (tacsim.annotations) ---
        var tabMarkup = CreatePagePanel();
        var mkLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        mkLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        mkLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        mkLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        mkLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        mkLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblMkHdr = new Label
        {
            Text = "REDLINE PINS & SHAPES (saved non-destructively in tacsim.annotations)",
            ForeColor = DarkTheme.Accent,
            Font = DarkTheme.SmallBold,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };
        _lstMarkup = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.SmallFont,
            IntegralHeight = false
        };
        _lstMarkup.SelectedIndexChanged += (_, _) => OnMarkupSelectionChanged();

        var mkEditRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 8, 0, 6) };
        mkEditRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        mkEditRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _cmbMarkupSeverity = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            FlatStyle = FlatStyle.Flat,
            Font = DarkTheme.SmallBold,
            Width = 104,
            Margin = new Padding(0, 0, 6, 0)
        };
        _cmbMarkupSeverity.Items.AddRange(["Clutter", "Hierarchy", "Bug", "Copy", "Idea"]);
        _cmbMarkupSeverity.SelectedIndex = 0;
        _txtMarkupLabel = DarkTheme.MakeTextBox("Short callout label...");
        _txtMarkupLabel.Dock = DockStyle.Fill;
        mkEditRow.Controls.Add(_cmbMarkupSeverity, 0, 0);
        mkEditRow.Controls.Add(_txtMarkupLabel, 1, 0);

        _txtMarkupNote = MakeCodeBox(DarkTheme.UiFont, wordWrap: true);
        _txtMarkupNote.ReadOnly = false;

        var mkBtnBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 0, 0) };
        _btnSaveMarkupItem = DarkTheme.MakeButton("Save Pin", primary: true);
        _btnSaveMarkupItem.Click += (_, _) => ApplySelectedMarkupEdit();
        _btnDeleteMarkupItem = DarkTheme.MakeButton("Delete", danger: true);
        _btnDeleteMarkupItem.Click += (_, _) => DeleteSelectedMarkupItem();
        _btnClearMarkup = DarkTheme.MakeButton("Clear All");
        _btnClearMarkup.Click += (_, _) => ClearAllMarkupItems();
        mkBtnBar.Controls.AddRange([_btnSaveMarkupItem, _btnDeleteMarkupItem, _btnClearMarkup]);

        mkLayout.Controls.Add(lblMkHdr, 0, 0);
        mkLayout.Controls.Add(_lstMarkup, 0, 1);
        mkLayout.Controls.Add(mkEditRow, 0, 2);
        mkLayout.Controls.Add(_txtMarkupNote, 0, 3);
        mkLayout.Controls.Add(mkBtnBar, 0, 4);
        tabMarkup.Controls.Add(mkLayout);

        // --- TAB 5: Raw PNG Chunks ---
        var tabChunks = CreatePagePanel();
        var chunkSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            BackColor = DarkTheme.Border
        };
        chunkSplit.Panel1.BackColor = DarkTheme.Surface;
        chunkSplit.Panel2.BackColor = DarkTheme.Surface;
        bool chunkSplitSized = false;
        chunkSplit.Layout += (_, _) =>
        {
            if (!chunkSplitSized && chunkSplit.Height > 200)
            {
                chunkSplitSized = true;
                chunkSplit.SplitterDistance = Math.Clamp(175, 90, chunkSplit.Height - 100);
            }
        };

        var chunkTop = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        chunkTop.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        chunkTop.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var chunkBtnRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 0, 0, 6) };
        _btnExportChunks = DarkTheme.MakeButton("Export All Chunks to .json...");
        _btnExportChunks.Enabled = false;
        _btnExportChunks.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_currentPngPath))
                ExportChunksRequested?.Invoke(_currentPngPath);
        };
        chunkBtnRow.Controls.Add(_btnExportChunks);

        _lstChunks = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = DarkTheme.InputBg,
            ForeColor = DarkTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = DarkTheme.MonoFont,
            IntegralHeight = false
        };
        _lstChunks.SelectedIndexChanged += (_, _) => ShowSelectedRawChunk();

        chunkTop.Controls.Add(chunkBtnRow, 0, 0);
        chunkTop.Controls.Add(_lstChunks, 0, 1);
        chunkSplit.Panel1.Controls.Add(chunkTop);

        _rtbRawChunk = MakeCodeBox(DarkTheme.MonoFont, wordWrap: false);
        chunkSplit.Panel2.Controls.Add(_rtbRawChunk);
        tabChunks.Controls.Add(chunkSplit);

        _tabPages.AddRange([tabOverview, tabPanels, tabHud, tabVision, tabMarkup, tabChunks]);
        foreach (var page in _tabPages)
            pageHost.Controls.Add(page);

        shell.Controls.Add(tabBar, 0, 0);
        shell.Controls.Add(pageHost, 0, 1);
        Controls.Add(shell);

        SelectTab(0);
    }

    private void SelectTab(int index)
    {
        _activeTabIndex = Math.Clamp(index, 0, _tabPages.Count - 1);
        for (int i = 0; i < _tabPages.Count; i++)
        {
            bool active = i == _activeTabIndex;
            _tabPages[i].Visible = active;
            var btn = _tabButtons[i];
            btn.BackColor = active ? DarkTheme.Selection : DarkTheme.Surface;
            btn.ForeColor = active ? DarkTheme.Text : DarkTheme.Muted;
            btn.FlatAppearance.BorderColor = active ? DarkTheme.Accent : DarkTheme.Border;
        }
    }

    private static Panel CreatePagePanel() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = DarkTheme.Surface,
        Padding = new Padding(10),
        Visible = false
    };

    private bool HasUnsavedText =>
        _currentEntry != null && (_txtTitle.Text != _loadedTitle || _txtDesignNote.Text != _loadedNote);

    public bool HasUnsavedMarkupEdit =>
        _editingMarkupId != null &&
        (_cmbMarkupSeverity.SelectedIndex != _loadedMarkupSeverity ||
         _txtMarkupLabel.Text != _loadedMarkupLabel ||
         _txtMarkupNote.Text != _loadedMarkupNote);

    public string? SelectedCanvasAnnotationId => SelectedMarkupItem()?.Id;

    public string? CurrentMediaPath => _currentPngPath;

    /// <summary>True when a title or note is typed but not saved, here or for another shot.</summary>
    public bool HasNotSaved => HasUnsavedText || _notSaved.Count > 0;

    /// <summary>
    /// Saves what is typed and not saved yet. To be called before the shot or its session goes away.
    /// False when that failed; the text is then kept and is in the boxes when the shot is shown again.
    /// </summary>
    public bool SaveUnsavedText()
    {
        FlushUnsavedMarkupEdit();
        return !HasUnsavedText || SaveText();
    }

    private void FlushUnsavedMarkupEdit()
    {
        if (_flushingMarkup || !HasUnsavedMarkupEdit || _editingMarkupId == null) return;
        var item = _currentMarkup.Items.FirstOrDefault(i => i.Id == _editingMarkupId);
        if (item == null) return;

        _flushingMarkup = true;
        try
        {
            if (_cmbMarkupSeverity.SelectedIndex >= 0)
                item.Severity = (AnnotationSeverity)_cmbMarkupSeverity.SelectedIndex;
            item.Label = _txtMarkupLabel.Text.Trim();
            item.Note = string.IsNullOrWhiteSpace(_txtMarkupNote.Text) ? null : _txtMarkupNote.Text.Trim();
            _loadedMarkupSeverity = (int)item.Severity;
            _loadedMarkupLabel = item.Label;
            _loadedMarkupNote = item.Note ?? string.Empty;
            CanvasAnnotationsEdited?.Invoke(_currentMarkup);
        }
        finally
        {
            _flushingMarkup = false;
        }
    }

    private bool SaveText()
    {
        string title = _txtTitle.Text, note = _txtDesignNote.Text;
        if (AnnotationSaver?.Invoke(_currentPngPath!, _currentEntry!.Sequence, title.Trim(), note.Trim()) != true)
        {
            _notSaved[_currentPngPath!] = (title, note);
            return false;
        }
        _loadedTitle = title;
        _loadedNote = note;
        _notSaved.Remove(_currentPngPath!);
        return true;
    }

    private void ShowSaveStatus(bool saved)
    {
        _lblSaveStatus.Text = saved ? "Saved!" : "Not saved";
        _lblSaveStatus.ForeColor = saved ? DarkTheme.Success : DarkTheme.Danger;
    }

    public void ClearSelection()
    {
        SaveUnsavedText();
        _currentPngPath = null;
        _currentEntry = null;
        _chunks.Clear();
        _panelEntries.Clear();
        _txtTitle.Text = _loadedTitle = string.Empty;
        _txtDesignNote.Text = _loadedNote = string.Empty;
        _lblSaveStatus.Text = string.Empty;
        _btnSaveNote.Enabled = false;
        _btnExportChunks.Enabled = false;
        _rtbOverview.Text = "Select a screenshot from the timeline on the left to inspect its embedded HUD, client panels, and vision metadata.";
        _lstPanelKeys.Items.Clear();
        _rtbPanelJson.Text = string.Empty;
        _rtbHud.Text = string.Empty;
        _rtbVision.Text = string.Empty;
        _currentMarkup = new AnnotationsChunk();
        RefreshMarkupList(null);
        _lstChunks.Items.Clear();
        _rtbRawChunk.Text = string.Empty;
    }

    public VisionChunk? LoadScreenshot(string pngPath, SessionShotEntry entry)
    {
        bool sameShot = string.Equals(_currentPngPath, pngPath, StringComparison.OrdinalIgnoreCase);
        if (!sameShot) SaveUnsavedText();

        // A capture loads the same shot again while the owner types: what is typed stays
        if (!sameShot || !HasUnsavedText)
        {
            _currentPngPath = pngPath;
            _lblSaveStatus.Text = string.Empty;
            _txtTitle.Text = entry.InferredTitle;
            _txtDesignNote.Text = entry.DesignNote ?? string.Empty;
            _loadedTitle = _txtTitle.Text;
            _loadedNote = _txtDesignNote.Text;
            if (_notSaved.TryGetValue(pngPath, out var kept))
            {
                (_txtTitle.Text, _txtDesignNote.Text) = kept;
                ShowSaveStatus(saved: false);
            }
        }
        _currentEntry = entry;
        _btnSaveNote.Enabled = true;
        _lblNoteHdr.Text = entry.IsVideo ? "DESIGN NOTE (saved in video sidecar)" : "DESIGN NOTE (saved in PNG tacsim.meta)";
        _btnSaveNote.Text = entry.IsVideo ? "Save Title & Note" : "Save Title & Note to PNG";
        _btnExportChunks.Enabled = File.Exists(pngPath);

        _chunks = new Dictionary<string, PngTextChunk>();
        MetaChunk? meta = null;
        HudChunk? hud = null;
        VisionChunk? vision = null;

        if (entry.IsVideo)
        {
            string sidecarPath = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
                ? Path.Combine(Path.GetDirectoryName(pngPath)!, entry.MetadataSidecarFileName)
                : Path.Combine(Path.GetDirectoryName(pngPath)!, $"{Path.GetFileNameWithoutExtension(pngPath)}.tacsim.json");

            if (File.Exists(sidecarPath))
            {
                try
                {
                    var sidecar = JsonSerializer.Deserialize<VideoMetadataSidecar>(File.ReadAllText(sidecarPath), TacSimJsonOptions.Pretty);
                    if (sidecar != null)
                    {
                        meta = sidecar.Meta;
                        hud = sidecar.Hud;
                        vision = sidecar.Vision;
                        _chunks[PngChunkKeywords.Meta] = new PngTextChunk(PngChunkKeywords.Meta, JsonSerializer.Serialize(sidecar.Meta, TacSimJsonOptions.Pretty), false);
                        if (sidecar.Hud != null)
                            _chunks[PngChunkKeywords.Hud] = new PngTextChunk(PngChunkKeywords.Hud, JsonSerializer.Serialize(sidecar.Hud, TacSimJsonOptions.Compact), false);
                        if (sidecar.Panels != null)
                            _chunks[PngChunkKeywords.Panels] = new PngTextChunk(PngChunkKeywords.Panels, JsonSerializer.Serialize(sidecar.Panels, TacSimJsonOptions.Compact), false);
                        if (sidecar.Vision != null)
                            _chunks[PngChunkKeywords.Vision] = new PngTextChunk(PngChunkKeywords.Vision, JsonSerializer.Serialize(sidecar.Vision, TacSimJsonOptions.Compact), false);
                    }
                }
                catch (Exception ex)
                {
                    _rtbOverview.Text = $"Failed to read video metadata sidecar: {ex.Message}";
                }
            }
        }
        else if (File.Exists(pngPath))
        {
            try
            {
                _chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
            }
            catch (Exception ex)
            {
                _rtbOverview.Text = $"Failed to read PNG chunks: {ex.Message}";
            }

            meta = TryDeserialize<MetaChunk>(PngChunkKeywords.Meta);
            hud = TryDeserialize<HudChunk>(PngChunkKeywords.Hud);
            vision = TryDeserialize<VisionChunk>(PngChunkKeywords.Vision);
        }

        RenderOverview(entry, meta, hud, vision);
        RenderPanelsTab();
        RenderHudTab(hud);
        RenderVisionTab(vision);
        if (!sameShot || !HasUnsavedMarkupEdit)
        {
            string? keepId = sameShot ? SelectedCanvasAnnotationId : null;
            _currentMarkup = TryDeserialize<AnnotationsChunk>(PngChunkKeywords.Annotations) ?? new AnnotationsChunk();
            _currentMarkup.Items ??= new();
            RefreshMarkupList(keepId);
        }
        RenderRawChunksTab();

        return vision;
    }

    public void RefreshRawChunksForAnnotations(AnnotationsChunk annotations)
    {
        if (_currentEntry == null || _currentEntry.IsVideo) return;
        _chunks[PngChunkKeywords.Annotations] = new PngTextChunk(
            PngChunkKeywords.Annotations,
            JsonSerializer.Serialize(annotations, TacSimJsonOptions.Pretty),
            Compressed: false);
        RenderRawChunksTab();
    }

    public void SetCanvasAnnotations(AnnotationsChunk annotations, string? selectedId = null, bool focusMarkupTab = false)
    {
        if (!_flushingMarkup && HasUnsavedMarkupEdit &&
            (selectedId == null || !string.Equals(selectedId, _editingMarkupId, StringComparison.Ordinal)))
        {
            FlushUnsavedMarkupEdit();
        }
        _currentMarkup = annotations;
        _currentMarkup.Items ??= new();
        RefreshMarkupList(selectedId ?? _editingMarkupId);
        if (focusMarkupTab) SelectTab(4);
    }

    private void RefreshMarkupList(string? selectedId)
    {
        _suppressMarkupEvents = true;
        try
        {
            _lstMarkup.BeginUpdate();
            _lstMarkup.Items.Clear();
            int selIdx = -1;
            for (int i = 0; i < _currentMarkup.Items.Count; i++)
            {
                var item = _currentMarkup.Items[i];
                string prefix = item.Kind == AnnotationKind.Pin ? $"#{item.Number}" : item.Kind.ToString().ToUpperInvariant();
                string label = string.IsNullOrWhiteSpace(item.Label) ? "(untitled)" : item.Label;
                _lstMarkup.Items.Add($"[{prefix}] [{item.Severity}] {label}");
                if (selectedId != null && item.Id == selectedId) selIdx = i;
            }
            _lstMarkup.EndUpdate();

            bool hasItems = _currentMarkup.Items.Count > 0;
            _btnClearMarkup.Enabled = hasItems;
            if (selIdx >= 0) _lstMarkup.SelectedIndex = selIdx;
            else if (hasItems) _lstMarkup.SelectedIndex = _currentMarkup.Items.Count - 1;
        }
        finally
        {
            _suppressMarkupEvents = false;
        }
        PopulateSelectedMarkupEditor();
    }

    private void OnMarkupSelectionChanged()
    {
        if (_suppressMarkupEvents) return;
        var nextItem = SelectedMarkupItem();
        if (HasUnsavedMarkupEdit && _editingMarkupId != null &&
            !string.Equals(nextItem?.Id, _editingMarkupId, StringComparison.Ordinal))
        {
            string? targetId = nextItem?.Id;
            FlushUnsavedMarkupEdit();
            if (targetId != null)
            {
                RefreshMarkupList(targetId);
                CanvasAnnotationSelected?.Invoke(targetId);
                return;
            }
        }
        PopulateSelectedMarkupEditor();
        CanvasAnnotationSelected?.Invoke(nextItem?.Id);
    }

    private CanvasAnnotation? SelectedMarkupItem() =>
        _lstMarkup.SelectedIndex >= 0 && _lstMarkup.SelectedIndex < _currentMarkup.Items.Count
            ? _currentMarkup.Items[_lstMarkup.SelectedIndex]
            : null;

    private void PopulateSelectedMarkupEditor()
    {
        var item = SelectedMarkupItem();
        bool enabled = item != null;
        _cmbMarkupSeverity.Enabled = enabled;
        _txtMarkupLabel.Enabled = enabled;
        _txtMarkupNote.Enabled = enabled;
        _btnSaveMarkupItem.Enabled = enabled;
        _btnDeleteMarkupItem.Enabled = enabled;
        if (item == null)
        {
            _editingMarkupId = null;
            _loadedMarkupSeverity = -1;
            _loadedMarkupLabel = string.Empty;
            _loadedMarkupNote = string.Empty;
            _txtMarkupLabel.Text = string.Empty;
            _txtMarkupNote.Text = string.Empty;
            return;
        }
        int sevIdx = (int)item.Severity;
        if (sevIdx >= 0 && sevIdx < _cmbMarkupSeverity.Items.Count)
            _cmbMarkupSeverity.SelectedIndex = sevIdx;
        _txtMarkupLabel.Text = item.Label;
        _txtMarkupNote.Text = item.Note ?? string.Empty;
        _editingMarkupId = item.Id;
        _loadedMarkupSeverity = _cmbMarkupSeverity.SelectedIndex;
        _loadedMarkupLabel = _txtMarkupLabel.Text;
        _loadedMarkupNote = _txtMarkupNote.Text;
    }

    private void ApplySelectedMarkupEdit()
    {
        var item = SelectedMarkupItem();
        if (item == null) return;
        if (_cmbMarkupSeverity.SelectedIndex >= 0)
            item.Severity = (AnnotationSeverity)_cmbMarkupSeverity.SelectedIndex;
        item.Label = _txtMarkupLabel.Text.Trim();
        item.Note = string.IsNullOrWhiteSpace(_txtMarkupNote.Text) ? null : _txtMarkupNote.Text.Trim();
        string id = item.Id;
        _loadedMarkupSeverity = (int)item.Severity;
        _loadedMarkupLabel = item.Label;
        _loadedMarkupNote = item.Note ?? string.Empty;
        RefreshMarkupList(id);
        CanvasAnnotationsEdited?.Invoke(_currentMarkup);
    }

    private void DeleteSelectedMarkupItem()
    {
        var item = SelectedMarkupItem();
        if (item == null) return;
        _editingMarkupId = null;
        _currentMarkup.Items.Remove(item);
        _currentMarkup.RenumberPins();
        RefreshMarkupList(null);
        CanvasAnnotationsEdited?.Invoke(_currentMarkup);
    }

    private void ClearAllMarkupItems()
    {
        if (_currentMarkup.Items.Count == 0) return;
        _editingMarkupId = null;
        _currentMarkup.Items.Clear();
        RefreshMarkupList(null);
        CanvasAnnotationsEdited?.Invoke(_currentMarkup);
    }

    private void RenderOverview(SessionShotEntry entry, MetaChunk? meta, HudChunk? hud, VisionChunk? vision) =>
        _rtbOverview.Text = BuildOverviewText(entry, meta, hud);

    internal static string BuildOverviewText(SessionShotEntry entry, MetaChunk? meta, HudChunk? hud)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Sequence   : #{entry.Sequence:D3}");
        sb.AppendLine($"File       : {entry.FileName}");
        sb.AppendLine($"Captured   : {entry.CapturedAtUtc}");
        sb.AppendLine($"Location   : {entry.Location}");
        if (!string.IsNullOrEmpty(entry.RoomId)) sb.AppendLine($"Room ID    : {entry.RoomId}");
        if (!string.IsNullOrEmpty(entry.Stage)) sb.AppendLine($"Stage      : {entry.Stage}");
        if (!string.IsNullOrEmpty(entry.ActiveScreen)) sb.AppendLine($"Screen     : {entry.ActiveScreen}");
        sb.AppendLine($"Resolution : {entry.Width} × {entry.Height}" + (meta != null ? $" @ {meta.Window.Dpi} DPI ({meta.Window.CaptureMethod})" : ""));
        if (entry.IsVideo)
        {
            double dur = entry.DurationSeconds ?? meta?.Video?.DurationSeconds ?? 0;
            int frames = entry.FrameCount ?? meta?.Video?.FrameCount ?? 0;
            double fps = entry.AverageFps ?? meta?.Video?.AverageFps ?? 0;
            sb.AppendLine($"Video      : H.264/MP4 · {dur:0.0}s · {frames} frames · {fps:0.0} fps");
        }
        var region = entry.CaptureRegion ?? meta?.CaptureRegion;
        if (region != null)
        {
            sb.AppendLine($"Region     : {region.ClientPixels.Width} × {region.ClientPixels.Height} @ ({region.ClientPixels.X}, {region.ClientPixels.Y}) of {region.SourceClientWidth} × {region.SourceClientHeight}");
        }
        string storageLabel = entry.IsVideo ? "MP4 + JSON sidecar" : $"{entry.ChunksPresent.Count} embedded iTXt chunks";
        sb.AppendLine($"File Size  : {entry.FileSizeBytes / 1024.0:N1} KB ({storageLabel})");
        sb.AppendLine();

        if (meta?.Diagnostics.Warnings is { Count: > 0 } warnings)
        {
            sb.AppendLine($"WARNINGS ({warnings.Count})");
            foreach (string warning in warnings) sb.AppendLine($"  ! {warning}");
            sb.AppendLine();
        }

        sb.AppendLine("OPEN MODALS & ACTIVE TABS");
        if (entry.OpenModals.Count == 0)
        {
            sb.AppendLine("  (none — main HUD viewport)");
        }
        else
        {
            foreach (string m in entry.OpenModals)
            {
                string tab = entry.ActiveTabs.TryGetValue(m, out string? t) ? $" [tab: {t}]" : string.Empty;
                sb.AppendLine($"  • {m}{tab}");
            }
        }
        sb.AppendLine();

        if (entry.Tags.Count > 0)
        {
            sb.AppendLine($"Tags       : {string.Join(", ", entry.Tags)}");
            sb.AppendLine();
        }

        if (hud != null)
        {
            sb.AppendLine("ACTIVE HUD ELEMENTS");
            if (!string.IsNullOrEmpty(hud.ShipAndClockText)) sb.AppendLine($"  Status Bar   : {hud.ShipAndClockText}");
            if (hud.IsArrivalWelcomeVisible) sb.AppendLine($"  Welcome Card : VISIBLE ({hud.ArrivalWelcomeQuestKey})");
            if (hud.IsRoomQuestBannerVisible) sb.AppendLine($"  Quest Banner : {hud.RoomQuestBannerText}");
            if (hud.IsInteractBannerVisible) sb.AppendLine($"  Interact     : {hud.InteractTitle}");
            if (hud.IsHelmFlightBarVisible) sb.AppendLine($"  Helm Bar     : {hud.HelmStatus}");
            if (hud.IsDockingHudVisible) sb.AppendLine($"  Docking HUD  : {hud.DockingTelemetry}");
            if (hud.QuickActionSlots.Count > 0) sb.AppendLine($"  Quick Slots  : {string.Join(" | ", hud.QuickActionSlots)}");
            if (hud.RoomNpcNames.Count > 0) sb.AppendLine($"  Room NPCs    : {string.Join(", ", hud.RoomNpcNames)}");
            sb.AppendLine();
        }

        if (meta != null)
        {
            sb.AppendLine("DIAGNOSTICS & BUILD");
            sb.AppendLine($"  Memory     : {(meta.Diagnostics.MemoryAttached ? $"Attached ({meta.PanelFeedKeys.Count} live feeds / {meta.AdvertisedPanelCount} advertised, {meta.Diagnostics.MemoryReadMs} ms)" : meta.Diagnostics.MemoryStatus)}");
            sb.AppendLine($"  Vision/OCR : {meta.Diagnostics.OcrLineCount} OCR lines, UI coverage {meta.Diagnostics.UiCoverageRatio:P1} ({meta.Diagnostics.VisionMs} ms)");
            sb.AppendLine($"  Naming     : {meta.NamingSource}");
            if (meta.Build != null)
                sb.AppendLine($"  Build      : {meta.Build.ShortCommit} (Unity {meta.Build.UnityVersion}, {meta.Build.BuiltAtUtc})");
        }

        return sb.ToString();
    }

    private void RenderPanelsTab()
    {
        _panelEntries.Clear();
        _rtbPanelJson.Text = string.Empty;

        if (!_chunks.TryGetValue(PngChunkKeywords.Panels, out var pChunk))
        {
            _lstPanelKeys.Items.Clear();
            _rtbPanelJson.Text = "(No tacsim.panels chunk in this screenshot — captured with --no-memory or Mono unavailable.)";
            return;
        }

        try
        {
            var root = JsonNode.Parse(pChunk.Text)?.AsObject();
            if (root == null) return;

            AddPanelNode("connection", "connection (server & character)", root["connection"]);
            AddPanelNode("roomView", "roomView (MushRoomView)", root["roomView"]);
            AddPanelNode("questsPanel", "questsPanel (MushQuestsPanel)", root["questsPanel"]);
            AddPanelNode("tradeAndShipState", "tradeAndShipState (market, cargo, ship)", root["tradeAndShipState"]);
            AddPanelNode("offers", "offers (panel.offers)", root["offers"]);
            AddPanelNode("planDraft", "planDraft (sailing plan)", root["planDraft"]);
            AddPanelNode("serverRequest", "serverRequest (question of the server)", root["serverRequest"]);
            AddPanelNode("social", "social (who, mail folder, channel)", root["social"]);
            AddPanelNode("mindWorkshop", "mindWorkshop (library, draft, reports)", root["mindWorkshop"]);
            AddPanelNode("advertisedPanels", "advertisedPanels (server registry)", root["advertisedPanels"]);

            if (root["panelFeeds"] is JsonObject feeds)
            {
                foreach (var kv in feeds.OrderBy(k => k.Key, StringComparer.Ordinal))
                    AddPanelNode($"feed:{kv.Key}", $"panelFeeds.{kv.Key}", kv.Value);
            }
            foreach (var (label, row) in PortFeedRows(root))
                AddPanelNode($"port:{label}", $"portFeeds.{label}", row);
            AddPanelNode("portFeedAnswers", "portFeedAnswers (headers of the answers)", root["portFeedAnswers"]);
        }
        catch (Exception ex)
        {
            _rtbPanelJson.Text = $"Failed to parse tacsim.panels JSON: {ex.Message}";
        }

        PopulatePanelList();
    }

    /// <summary>The sections of the port feeds, each with its parameters and what is known of it. An old capture has none.</summary>
    internal static IEnumerable<(string Label, JsonNode Row)> PortFeedRows(JsonObject root)
    {
        foreach (var row in (root["portFeeds"] as JsonArray ?? []).OfType<JsonObject>())
        {
            string label = $"{row["feed"]}";
            if (row["section"] is { } section) label += $"/{section}";
            if (row["params"] is { } queryParams) label += $" {queryParams.ToJsonString(TacSimJsonOptions.Compact)}";
            string known = $"{row["state"]}";
            if (row["old"]?.GetValue<bool>() == true) known += ", old";
            if (row["shown"]?.GetValue<int>() > 0) known += ", shown";
            yield return ($"{label} ({known})", row);
        }
    }

    private void AddPanelNode(string key, string label, JsonNode? node)
    {
        if (node == null) return;
        string pretty = node.ToJsonString(TacSimJsonOptions.Pretty);
        string sizeLabel = pretty.Length >= 1024 ? $"{pretty.Length / 1024.0:0.0} KB" : $"{pretty.Length} B";
        _panelEntries.Add((key, $"{label}  [{sizeLabel}]", pretty));
    }

    private void PopulatePanelList()
    {
        string q = _txtPanelFilter.Text.Trim();
        _lstPanelKeys.BeginUpdate();
        _lstPanelKeys.Items.Clear();
        foreach (var item in _panelEntries)
        {
            if (string.IsNullOrEmpty(q) ||
                item.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.Key.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _lstPanelKeys.Items.Add(item.Label);
            }
        }
        _lstPanelKeys.EndUpdate();
        if (_lstPanelKeys.Items.Count > 0)
            _lstPanelKeys.SelectedIndex = 0;
        else
            _rtbPanelJson.Text = "(No panels match filter.)";
    }

    private void ShowSelectedPanelJson()
    {
        if (_lstPanelKeys.SelectedItem is not string label) return;
        var match = _panelEntries.FirstOrDefault(p => p.Label == label);
        _rtbPanelJson.Text = match.JsonText ?? string.Empty;
    }

    private void RenderHudTab(HudChunk? hud)
    {
        if (hud == null)
        {
            _rtbHud.Text = "(No tacsim.hud chunk embedded in this screenshot.)";
            return;
        }
        _rtbHud.Text = JsonSerializer.Serialize(hud, TacSimJsonOptions.Pretty);
    }

    private void RenderVisionTab(VisionChunk? vision)
    {
        if (vision == null)
        {
            _rtbVision.Text = "(No tacsim.vision chunk embedded in this screenshot.)";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Image Size     : {vision.ImageWidth} × {vision.ImageHeight}");
        sb.AppendLine($"OCR Engine     : {(vision.OcrAvailable ? vision.OcrLanguage : "Unavailable")}");
        sb.AppendLine($"UI Coverage    : {vision.UiCoverageRatio:P1} ({vision.DetectedUiRegions.Count} detected UI panel regions)");
        sb.AppendLine($"Modal Overlay  : {(vision.HasVisualModalOverlay ? $"YES ({vision.InferredModalTitleOcr ?? "untitled"})" : "No")}");
        sb.AppendLine($"Location (OCR) : {vision.InferredLocationOcr ?? "(none)"}");
        sb.AppendLine($"Context (OCR)  : {vision.InferredContextStripOcr ?? "(none)"}");
        sb.AppendLine();
        sb.AppendLine($"OCR LINES BY HUD ZONE ({vision.OcrLines.Count} total)");
        foreach (var grp in vision.OcrLines.GroupBy(l => l.Zone).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            sb.AppendLine($"[{grp.Key}]");
            foreach (var l in grp)
                sb.AppendLine($"  ({l.NormalizedBounds.X:0.00},{l.NormalizedBounds.Y:0.00}) {l.Text}");
        }
        _rtbVision.Text = sb.ToString();
    }

    private void RenderRawChunksTab()
    {
        _lstChunks.BeginUpdate();
        _lstChunks.Items.Clear();
        foreach (var kv in _chunks)
        {
            string mode = kv.Value.Compressed ? "iTXt+zlib" : "iTXt raw ";
            _lstChunks.Items.Add($"{kv.Key,-16} | {mode} | {kv.Value.Text.Length,8:N0} chars");
        }
        _lstChunks.EndUpdate();

        if (_lstChunks.Items.Count > 0)
            _lstChunks.SelectedIndex = 0;
        else
            _rtbRawChunk.Text = "(No PNG iTXt chunks found.)";
    }

    private void ShowSelectedRawChunk()
    {
        if (_lstChunks.SelectedIndex < 0) return;
        var kv = _chunks.ElementAtOrDefault(_lstChunks.SelectedIndex);
        if (string.IsNullOrEmpty(kv.Key)) return;

        string raw = kv.Value.Text;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            _rtbRawChunk.Text = JsonSerializer.Serialize(doc.RootElement, TacSimJsonOptions.Pretty);
        }
        catch
        {
            _rtbRawChunk.Text = raw;
        }
    }

    private T? TryDeserialize<T>(string chunkKeyword) where T : class
    {
        if (!_chunks.TryGetValue(chunkKeyword, out var c)) return null;
        try { return JsonSerializer.Deserialize<T>(c.Text, TacSimJsonOptions.Pretty); }
        catch { return null; }
    }

    private static RichTextBox MakeCodeBox(Font font, bool wordWrap) => new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BackColor = DarkTheme.InputBg,
        ForeColor = DarkTheme.Text,
        BorderStyle = BorderStyle.FixedSingle,
        Font = font,
        WordWrap = wordWrap,
        ScrollBars = wordWrap ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.Both
    };
}
