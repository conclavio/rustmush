using System.Drawing;
using TacSimShot.Naming;

namespace TacSimShot.App;

/// <summary>
/// Modal dialog for creating a new design screenshot session (or editing an existing session's title/goal).
/// </summary>
public sealed class NewSessionDialog : Form
{
    private readonly TableLayoutPanel _root;
    private readonly TextBox _txtName;
    private readonly TextBox _txtDesc;
    private readonly Label _lblSlugPreview;

    public string SessionName => _txtName.Text.Trim();
    public string? SessionDescription => string.IsNullOrWhiteSpace(_txtDesc.Text) ? null : _txtDesc.Text.Trim();

    private int S(int px) => DarkTheme.S(this, px);

    public NewSessionDialog(bool isEdit = false, string? initialName = null, string? initialDescription = null)
    {
        Text = isEdit ? "Edit Design Session" : "Create New Design Session";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(S(520), S(310));

        _root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(S(18)),
            ColumnCount = 1,
            RowCount = 6
        };
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblName = new Label
        {
            Text = "Session Name (e.g. Onboarding Tour, Trade Terminal Pass):",
            UseMnemonic = false,
            ForeColor = DarkTheme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, S(5))
        };

        _txtName = DarkTheme.MakeTextBox("Guided Tutorial Pass 1");
        _txtName.Text = initialName ?? $"Design Pass {DateTime.Now:MMM dd HHmm}";
        _txtName.Dock = DockStyle.Fill;

        _lblSlugPreview = new Label
        {
            UseMnemonic = false,
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(0, S(4), 0, S(12)),
            Visible = !isEdit
        };
        UpdateSlugPreview();
        _txtName.TextChanged += (_, _) => UpdateSlugPreview();

        var lblDesc = new Label
        {
            Text = "Design Goal / Notes (optional):",
            UseMnemonic = false,
            ForeColor = DarkTheme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, S(5))
        };

        _txtDesc = DarkTheme.MakeTextBox("e.g. Collect arrival, quest journal, registry, and exchange screens in order");
        _txtDesc.Text = initialDescription ?? string.Empty;
        _txtDesc.Multiline = true;
        _txtDesc.MinimumSize = new Size(0, S(72));
        _txtDesc.Dock = DockStyle.Fill;
        _txtDesc.ScrollBars = ScrollBars.Vertical;

        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, S(12), 0, 0)
        };
        var btnOk = DarkTheme.MakeScaledButton(this, isEdit ? "Save Session" : "Create Session", primary: true, minLogicalWidth: 132);
        var btnCancel = DarkTheme.MakeScaledButton(this, "Cancel", minLogicalWidth: 92);
        btnOk.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_txtName.Text))
            {
                _txtName.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        btnBar.Controls.Add(btnOk);
        btnBar.Controls.Add(btnCancel);

        _root.Controls.Add(lblName, 0, 0);
        _root.Controls.Add(_txtName, 0, 1);
        _root.Controls.Add(_lblSlugPreview, 0, 2);
        _root.Controls.Add(lblDesc, 0, 3);
        _root.Controls.Add(_txtDesc, 0, 4);
        _root.Controls.Add(btnBar, 0, 5);

        Controls.Add(_root);
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        DarkTheme.FitAndCenterDialog(
            this,
            logicalWidth: 520,
            logicalHeight: 320,
            minLogicalWidth: 460,
            minLogicalHeight: 280,
            measureRoot: _root,
            extraLogicalHeight: 20);
    }

    private void UpdateSlugPreview()
    {
        string slug = ScreenshotNamer.Slugify(_txtName.Text, 48);
        _lblSlugPreview.Text = $"Folder: {(string.IsNullOrEmpty(slug) ? "(auto-generated)" : slug)}/";
    }
}
