using System.Drawing;
using System.Drawing.Drawing2D;

namespace OpenCodeGoWidget;

/// <summary>Settings dialog: paste an OpenCode Go API key, or use the local OpenCode login.</summary>
internal sealed class SettingsForm : Form
{
    private static readonly Color Bg = Color.FromArgb(17, 21, 29);
    private static readonly Color Card = Color.FromArgb(26, 32, 44);
    private static readonly Color Border = Color.FromArgb(45, 55, 72);
    private static readonly Color TextMain = Color.FromArgb(235, 241, 250);
    private static readonly Color TextDim = Color.FromArgb(148, 163, 184);
    private static readonly Color Accent = Color.FromArgb(74, 222, 128);

    private readonly TextBox _keyBox;
    private readonly CheckBox _useLocal;
    private readonly TextBox _baseBox;
    private readonly Button _save;
    private readonly Button _cancel;
    private readonly LinkLabel _console;
    private const float CornerRadius = 12f;

    public AppConfig Result { get; }

    public SettingsForm(AppConfig current)
    {
        Result = new AppConfig
        {
            ApiKey = current.ApiKey,
            ApiBase = current.ApiBase,
            PollSeconds = current.PollSeconds,
            UseLocalOpenCode = current.UseLocalOpenCode
        };

        Text = "OpenCode Go Widget — Settings";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Bg;
        Font = new Font("Segoe UI", 9f, GraphicsUnit.Point);
        ClientSize = new Size(430, 312);
        Padding = new Padding(1);

        var title = new Label
        {
            Text = "OpenCode Go usage source",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = TextMain,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 16)
        };
        Controls.Add(title);

        var sub = new Label
        {
            Text = "The widget reads your Go plan meters (5h · weekly · monthly).",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = TextDim,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 42)
        };
        Controls.Add(sub);

        var keyLabel = new Label
        {
            Text = "OpenCode Go API key",
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = TextMain,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 76)
        };
        Controls.Add(keyLabel);

        _keyBox = new TextBox
        {
            Location = new Point(20, 98),
            Width = 390,
            Height = 30,
            BorderStyle = BorderStyle.None,
            BackColor = Card,
            ForeColor = TextMain,
            Font = new Font("Consolas", 10f),
            UseSystemPasswordChar = true,
            Text = current.ApiKey ?? ""
        };
        Controls.Add(_keyBox);

        var showKey = new CheckBox
        {
            Text = "Show key",
            ForeColor = TextDim,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 133)
        };
        showKey.CheckedChanged += (_, _) => _keyBox.UseSystemPasswordChar = !showKey.Checked;
        Controls.Add(showKey);

        _console = new LinkLabel
        {
            Text = "Get a key at opencode.ai/console",
            LinkColor = Color.FromArgb(125, 211, 252),
            ActiveLinkColor = Color.White,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(310, 135),
            Font = new Font("Segoe UI", 8.5f)
        };
        _console.LinkClicked += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://opencode.ai/console/api") { UseShellExecute = true }); } catch { }
        };
        Controls.Add(_console);

        _useLocal = new CheckBox
        {
            Text = "Use the local OpenCode login when no API key is set (reads opencode.db)",
            ForeColor = TextDim,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 166),
            Checked = current.UseLocalOpenCode
        };
        Controls.Add(_useLocal);

        var baseLabel = new Label
        {
            Text = "API base (optional)",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = TextDim,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 196)
        };
        Controls.Add(baseLabel);

        _baseBox = new TextBox
        {
            Location = new Point(20, 216),
            Width = 390,
            BorderStyle = BorderStyle.None,
            BackColor = Card,
            ForeColor = TextMain,
            Font = new Font("Consolas", 9.5f),
            Text = current.ApiBase ?? ""
        };
        Controls.Add(_baseBox);

        var hint = new Label
        {
            Text = "Default: https://opencode.ai  →  GET /zen/go/v1/usage",
            Font = new Font("Segoe UI", 8f),
            ForeColor = Color.FromArgb(100, 116, 139),
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(20, 240)
        };
        Controls.Add(hint);

        _save = MakeButton("Save", new Point(232, 268), true);
        _cancel = MakeButton("Cancel", new Point(322, 268), false);
        _save.Click += (_, _) =>
        {
            Result.ApiKey = string.IsNullOrWhiteSpace(_keyBox.Text) ? null : _keyBox.Text.Trim();
            Result.ApiBase = string.IsNullOrWhiteSpace(_baseBox.Text) ? null : _baseBox.Text.Trim();
            Result.UseLocalOpenCode = _useLocal.Checked;
            DialogResult = DialogResult.OK;
            Close();
        };
        _cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(_save);
        Controls.Add(_cancel);

        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
    }

    private Button MakeButton(string text, Point loc, bool primary)
    {
        var b = new Button
        {
            Text = text,
            Location = loc,
            Size = new Size(82, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Card,
            ForeColor = primary ? Color.FromArgb(10, 20, 14) : TextMain,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        try
        {
            var r = new RectangleF(0, 0, Width, Height);
            var path = new GraphicsPath();
            var d = CornerRadius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
            path.Dispose();
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var borderPath = RoundedPath(new RectangleF(0.5f, 0.5f, ClientSize.Width - 1f, ClientSize.Height - 1f), CornerRadius);
        using var pen = new Pen(Border, 1f);
        g.DrawPath(pen, borderPath);
    }

    private static GraphicsPath RoundedPath(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
