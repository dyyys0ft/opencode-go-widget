using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace OpenCodeGoWidget;

/// <summary>Custom-drawn dark popup that shows per-window usage details.</summary>
internal sealed class PopupForm : Form
{
    private static readonly Color Bg = Color.FromArgb(17, 21, 29);
    private static readonly Color Card = Color.FromArgb(26, 32, 44);
    private static readonly Color Border = Color.FromArgb(45, 55, 72);
    private static readonly Color TextMain = Color.FromArgb(235, 241, 250);
    private static readonly Color TextDim = Color.FromArgb(148, 163, 184);
    private static readonly Color TextFaint = Color.FromArgb(100, 116, 139);
    private static readonly Color Track = Color.FromArgb(44, 54, 70);

    private const int W = 388;
    private const int HeaderH = 58;
    private const int RowH = 86;
    private const int FooterH = 42;
    private const int PadX = 18;

    private UsageSnapshot _snap = UsageSnapshot.Empty;
    private string _statusLine = "";
    private bool _refreshing;
    private long _tick;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 500 };

    public event Action? RefreshRequested;
    public event Action? OpenConsoleRequested;
    public event Action? SettingsRequested;
    public event Action? QuitRequested;

    private Rectangle _hitRefresh, _hitQuit, _hitConsole, _hitSettings;

    public PopupForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        BackColor = Bg;
        Font = new Font("Segoe UI", 9f, GraphicsUnit.Point);
        AutoScaleMode = AutoScaleMode.None;
        Text = "OpenCode Go Usage";
        Width = W;

        _anim.Tick += (_, _) =>
        {
            _tick++;
            Invalidate();
        };
    }

    public void SetSnapshot(UsageSnapshot snap)
    {
        _snap = snap;
        _refreshing = false;
        if (snap.Ok)
            _statusLine = "Updated " + (snap.FetchedAt ?? DateTime.UtcNow).ToLocalTime().ToString("HH:mm:ss");
        else
            _statusLine = snap.Error ?? "Unavailable";
        LayoutHeight();
        Invalidate();
    }

    public void SetRefreshing()
    {
        _refreshing = true;
        _statusLine = "Refreshing…";
        Invalidate();
    }

    public void StartTicking()
    {
        _anim.Start();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) _anim.Start(); else _anim.Stop();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _anim.Stop();
        base.OnFormClosed(e);
    }

    private int RowsCount()
    {
        int n = 0;
        if (_snap.FiveHour != null) n++;
        if (_snap.Week != null) n++;
        if (_snap.Month != null) n++;
        return Math.Max(n, 1); // always reserve one row for the empty/error state
    }

    private void LayoutHeight()
    {
        int content = HeaderH + RowsCount() * RowH + FooterH + 2;
        if (Height != content) Height = content;
        ApplyRoundedRegion();
    }

    /// <summary>Clip the window to a rounded rectangle (real rounded corners).</summary>
    private void ApplyRoundedRegion()
    {
        try
        {
            using var path = RoundedRect(new RectangleF(0, 0, Width, Height), CornerRadius);
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }
        catch { }
    }

    private const float CornerRadius = 12f;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRoundedRegion();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRoundedRegion();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _hitRefresh.Contains(e.Location) || _hitConsole.Contains(e.Location) || _hitQuit.Contains(e.Location) || _hitSettings.Contains(e.Location)
            ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Cursor = Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (_hitRefresh.Contains(e.Location)) { RefreshRequested?.Invoke(); return; }
        if (_hitConsole.Contains(e.Location)) { OpenConsoleRequested?.Invoke(); return; }
        if (_hitSettings.Contains(e.Location)) { SettingsRequested?.Invoke(); return; }
        if (_hitQuit.Contains(e.Location)) { QuitRequested?.Invoke(); return; }
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        g.Clear(BackColor);
        // Rounded border (matches the rounded window region).
        using (var borderPath = RoundedRect(new RectangleF(0.5f, 0.5f, ClientSize.Width - 1f, ClientSize.Height - 1f), CornerRadius))
        using (var borderPen = new Pen(Border, 1f))
            g.DrawPath(borderPen, borderPath);

        DrawHeader(g);

        int y = HeaderH;
        if (_snap.FiveHour == null && _snap.Week == null && _snap.Month == null)
        {
            DrawEmptyState(g, y);
        }
        else
        {
            if (_snap.FiveHour != null) { DrawMeterRow(g, y, _snap.FiveHour, "5-Hour Limit", "rolling window"); y += RowH; }
            if (_snap.Week != null) { DrawMeterRow(g, y, _snap.Week, "Weekly Limit", "resets Monday 00:00 UTC"); y += RowH; }
            if (_snap.Month != null) { DrawMeterRow(g, y, _snap.Month, "Monthly Limit", "billing period"); y += RowH; }
        }

        DrawFooter(g, y);
    }

    private void DrawHeader(Graphics g)
    {
        // Small app glyph
        var iconRect = new Rectangle(PadX, 16, 26, 26);
        using (var path = RoundedRect(iconRect, 7))
        using (var b = new SolidBrush(Color.FromArgb(30, 41, 59)))
            g.FillPath(b, path);
        using (var pen = new Pen(Color.FromArgb(74, 222, 128), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            var ring = new RectangleF(iconRect.X + 6, iconRect.Y + 6, 14, 14);
            double sweep = _snap.FiveHour != null ? Math.Clamp(_snap.FiveHour.Percent * 3.6, 0, 359) : 0;
            g.DrawEllipse(new Pen(Color.FromArgb(51, 65, 85), 3f), ring);
            if (sweep > 1) g.DrawArc(pen, ring, -90, (float)sweep);
            else g.FillEllipse(new SolidBrush(Color.FromArgb(74, 222, 128)), ring.X + 4.5f, ring.Y + 4.5f, 5, 5);
        }

        using var titleFont = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var subFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        using var white = new SolidBrush(TextMain);
        using var dim = new SolidBrush(TextDim);
        g.DrawString(_snap.PlanDisplay, titleFont, white, PadX + 36, 13);

        string sub = _snap.Ok
            ? (_snap.AccountLabel ?? "subscription") + (_snap.BillingPeriod != null ? " · " + _snap.BillingPeriod : "")
            : "OpenCode Console";
        g.DrawString(sub, subFont, dim, PadX + 37, 35);

        // Refresh button
        _hitRefresh = new Rectangle(ClientSize.Width - PadX - 26, 16, 26, 26);
        DrawIconButton(g, _hitRefresh, "↻", _refreshing);

        // Divider
        using var borderPen = new Pen(Border, 1f);
        g.DrawLine(borderPen, PadX, HeaderH - 8, ClientSize.Width - PadX, HeaderH - 8);
    }

    private static void DrawIconButton(Graphics g, Rectangle r, string glyph, bool spin)
    {
        using (var hover = new SolidBrush(Color.FromArgb(30, 41, 59)))
        using (var path = RoundedRect(r, 7))
            g.FillPath(hover, path);
        using var f = new Font("Segoe UI Symbol", 11f, FontStyle.Regular, GraphicsUnit.Point);
        using var b = new SolidBrush(Color.FromArgb(203, 213, 225));
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, f, b, new RectangleF(r.X, r.Y - 1, r.Width, r.Height), fmt);
    }

    private void DrawMeterRow(Graphics g, int y, MeterInfo m, string title, string hint)
    {
        var card = new RectangleF(12, y + 5, ClientSize.Width - 24, RowH - 10);
        using (var path = RoundedRect(card, 10))
        using (var b = new SolidBrush(Card))
        using (var pen = new Pen(Color.FromArgb(38, 47, 62), 1f))
        {
            g.FillPath(b, path);
            g.DrawPath(pen, path);
        }

        double pct = m.Percent;
        double leftPct = m.RemainingPercent;
        var accent = IconRenderer.StatusColor(pct);

        using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var pctFont = new Font("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Point);
        using var smallFont = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        using var white = new SolidBrush(TextMain);
        using var dim = new SolidBrush(TextDim);
        using var faint = new SolidBrush(TextFaint);
        using var accentBrush = new SolidBrush(accent);

        // Left column: title + hint
        g.DrawString(title, titleFont, white, card.X + 14, card.Y + 9);
        g.DrawString(hint, smallFont, faint, card.X + 14, card.Y + 25);

        // Right column: big remaining percent + used subtitle
        string big = Math.Round(leftPct) + "%";
        string usedStr = "left · " + Math.Round(pct) + "% used";
        var bigSize = g.MeasureString(big, pctFont);
        var usedSize = g.MeasureString(usedStr, smallFont);
        float rightEdge = card.Right - 14;
        g.DrawString(big, pctFont, accentBrush, rightEdge - bigSize.Width, card.Y + 5);
        g.DrawString(usedStr, smallFont, dim, rightEdge - usedSize.Width, card.Y + 29);

        // Progress bar: filled = used percent
        float barX = card.X + 14;
        float barW = card.Width - 28;
        float barY = card.Y + 49;
        float barH = 6;
        using (var trackPath = RoundedRect(new RectangleF(barX, barY, barW, barH), barH / 2))
        using (var tb = new SolidBrush(Track))
            g.FillPath(tb, trackPath);
        float fillW = (float)(barW * Math.Clamp(pct / 100.0, 0, 1));
        if (fillW > 0.5f)
        {
            fillW = Math.Max(fillW, barH);
            using var fillPath = RoundedRect(new RectangleF(barX, barY, Math.Min(fillW, barW), barH), barH / 2);
            using var fb = new SolidBrush(accent);
            g.FillPath(fb, fillPath);
        }

        // Footer micro-line under the bar: reset countdown
        string reset = FormatReset(m);
        if (!string.IsNullOrEmpty(reset))
        {
            var resetSize = g.MeasureString(reset, smallFont);
            g.DrawString(reset, smallFont, dim, card.Right - 14 - resetSize.Width, barY + 9);
        }
    }

    private string FormatReset(MeterInfo m)
    {
        if (m.ResetsAt == null) return "";
        var now = DateTime.UtcNow;
        var span = m.ResetsAt.Value - now;
        if (span.TotalSeconds <= 0) return "resetting…";
        string cd = FormatCountdown(span);
        string when = m.ResetsAt.Value.ToLocalTime().ToString("ddd HH:mm");
        return "resets in " + cd + " · " + when;
    }

    public static string FormatCountdown(TimeSpan s)
    {
        if (s.TotalDays >= 1) return $"{(int)s.TotalDays}d {s.Hours}h";
        if (s.TotalHours >= 1) return $"{(int)s.TotalHours}h {s.Minutes}m";
        if (s.TotalMinutes >= 1) return $"{(int)s.TotalMinutes}m {s.Seconds}s";
        return Math.Max(0, (int)s.TotalSeconds) + "s";
    }

    private void DrawEmptyState(Graphics g, int y)
    {
        var card = new RectangleF(12, y + 5, ClientSize.Width - 24, RowH - 10);
        using (var path = RoundedRect(card, 10))
        using (var b = new SolidBrush(Card))
            g.FillPath(b, path);

        using var titleFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var smallFont = new Font("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        using var white = new SolidBrush(TextMain);
        using var dim = new SolidBrush(TextDim);
        g.DrawString(_refreshing ? "Loading usage…" : "No usage data yet", titleFont, white, card.X + 14, card.Y + 12);
        var msg = _statusLine.Length > 78 ? _statusLine[..78] + "…" : _statusLine;
        g.DrawString(msg, smallFont, dim, card.X + 14, card.Y + 30);
    }

    private void DrawFooter(Graphics g, int y)
    {
        using var borderPen = new Pen(Border, 1f);
        g.DrawLine(borderPen, PadX, y + 2, ClientSize.Width - PadX, y + 2);

        using var smallFont = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        using var dim = new SolidBrush(TextDim);
        using var faint = new SolidBrush(TextFaint);

        string status = _statusLine;
        if (status.Length > 46) status = status[..45] + "…";
        g.DrawString(status, smallFont, dim, PadX, y + 14);

        // Right-side action links
        _hitSettings = new Rectangle(ClientSize.Width - PadX - 238, y + 8, 70, 24);
        _hitConsole = new Rectangle(ClientSize.Width - PadX - 166, y + 8, 60, 24);
        _hitQuit = new Rectangle(ClientSize.Width - PadX - 56, y + 8, 44, 24);
        using var linkFont = new Font("Segoe UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        using var link = new SolidBrush(Color.FromArgb(125, 211, 252));
        var fmtRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        g.DrawString("Settings", linkFont, link, new RectangleF(_hitSettings.X, _hitSettings.Y, _hitSettings.Width, _hitSettings.Height), fmtRight);
        g.DrawString("Console", linkFont, link, new RectangleF(_hitConsole.X, _hitConsole.Y, _hitConsole.Width, _hitConsole.Height), fmtRight);
        g.DrawString("Quit", linkFont, faint, new RectangleF(_hitQuit.X, _hitQuit.Y, _hitQuit.Width, _hitQuit.Height), fmtRight);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
