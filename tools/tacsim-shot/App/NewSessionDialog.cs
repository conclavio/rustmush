using System.Drawing;
using TacSimShot.Naming;

namespace TacSimShot.App;

/// <summary>
/// Modal dialog for creating a new design screenshot session (or editing an existing session's title/goal).
/// </summary>
public sealed class NewSessionDialog : Form
{
    private readonly TextBox _txtName;
    private readonly TextBox _txtDesc;
    private readonly Label _lblSlugPreview;

    public string SessionName => _txtName.Text.Trim();
    public string? SessionDescription => string.IsNullOrWhiteSpace(_txtDesc.Text) ? null : _txtDesc.Text.Trim();

    public NewSessionDialog(bool isEdit = false, string? initialName = null, string? initialDescription = null)
    {
        Text = isEdit ? "Edit Design Session" : "Create New Design Session";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = DarkTheme.Bg;
        ForeColor = DarkTheme.Text;
        Font = DarkTheme.UiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(470, 285);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 1,
            RowCount = 6
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var lblName = new Label
        {
            Text = "Session Name (e.g. Onboarding Tour, Trade Terminal Pass):",
            ForeColor = DarkTheme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 5)
        };

        _txtName = DarkTheme.MakeTextBox("Guided Tutorial Pass 1");
        _txtName.Text = initialName ?? $"Design Pass {DateTime.Now:MMM dd HHmm}";
        _txtName.Dock = DockStyle.Fill;

        _lblSlugPreview = new Label
        {
            ForeColor = DarkTheme.Muted,
            Font = DarkTheme.SmallFont,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 12),
            Visible = !isEdit
        };
        UpdateSlugPreview();
        _txtName.TextChanged += (_, _) => UpdateSlugPreview();

        var lblDesc = new Label
        {
            Text = "Design Goal / Notes (optional):",
            ForeColor = DarkTheme.Text,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 5)
        };

        _txtDesc = DarkTheme.MakeTextBox("e.g. Collect arrival, quest journal, registry, and exchange screens in order");
        _txtDesc.Text = initialDescription ?? string.Empty;
        _txtDesc.Multiline = true;
        _txtDesc.Dock = DockStyle.Fill;
        _txtDesc.ScrollBars = ScrollBars.Vertical;

        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 12, 0, 0)
        };
        var btnOk = DarkTheme.MakeButton(isEdit ? "Save Session" : "Create Session", primary: true, width: 132);
        var btnCancel = DarkTheme.MakeButton("Cancel", width: 92);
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

        root.Controls.Add(lblName, 0, 0);
        root.Controls.Add(_txtName, 0, 1);
        root.Controls.Add(_lblSlugPreview, 0, 2);
        root.Controls.Add(lblDesc, 0, 3);
        root.Controls.Add(_txtDesc, 0, 4);
        root.Controls.Add(btnBar, 0, 5);

        Controls.Add(root);
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTheme.EnableDarkTitleBar(this);
    }

    private void UpdateSlugPreview()
    {
        string slug = ScreenshotNamer.Slugify(_txtName.Text, 48);
        _lblSlugPreview.Text = $"Folder: {(string.IsNullOrEmpty(slug) ? "(auto-generated)" : slug)}/";
    }
}
