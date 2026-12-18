using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace OpenCodeGoWidget;

/// <summary>
/// Compact always-on-top panel: a vertical wordmark rail on the left, three
/// circular ring gauges labelled 5h · Week · Month, a line showing when the
/// monthly allowance resets, and a pin button that keeps the widget visible.
/// Each ring shows the CURRENT (used) % and fills with it; colour by usage:
/// green when used &lt; 15% (remaining &gt; 85), yellow 15..80%, red above 80%.
/// </summary>
internal sealed class PopupForm : Form
{
    private static readonly Color Bg = Color.FromArgb(17, 21, 29);
    private static readonly Color Border = Color.FromArgb(45, 55, 72);
    private static readonly Color TextMain = Color.FromArgb(235, 241, 250);
    private static readonly Color TextDim = Color.FromArgb(148, 163, 184);
    private static readonly Color TextFaint = Color.FromArgb(100, 116, 139);
    private static readonly Color Track = Color.FromArgb(44, 54, 70);
    private static readonly Color LoadingAccent = Color.FromArgb(125, 211, 252);
    private static readonly Color LoadingTrailNear = Color.FromArgb(110, 125, 211, 252);
    private static readonly Color LoadingTrailFar = Color.FromArgb(45, 125, 211, 252);

    // Layout: vertical wordmark rail on the left, then 3 rings of 62px with 10px gaps,
    // a monthly-reset line under them and the footer links at the bottom.
    private const int W = 250;
    private const int H = 158;
    private const int RailW = 30;
    private const int RingsLeft = 32;
    private const int RingSize = 62;
    private const int RingGap = 10;
    private const int RingTop = 30;
    private const int LabelBelow = 16;
    private const int ResetTop = 109;
    private const int ResetH = 16;
    private const float CornerRadius = 12f;

    private UsageSnapshot _snap = UsageSnapshot.Empty;
    private string _statusLine = "";
    private bool _refreshing;
    private bool _pinned;
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 30 };

    public event Action? RefreshRequested;
    public event Action? OpenConsoleRequested;
    public event Action? SettingsRequested;
    public event Action? QuitRequested;
    public event Action<bool>? PinnedChanged;

    private Rectangle _hitPin = Rectangle.Empty, _hitRefresh = Rectangle.Empty,
        _hitConsole = Rectangle.Empty, _hitQuit = Rectangle.Empty, _hitSettings = Rectangle.Empty;
    private bool _dragging;
    private Point _dragStart;
    private Point _dragOrigin;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsPinned
    {
        get => _pinned;
        set
        {
            if (_pinned == value) return;
            _pinned = value;
            TopMost = value;
            Invalidate();
        }
    }

    public PopupForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = false;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        BackColor = Bg;
        Font = new Font("Segoe UI", 9f, GraphicsUnit.Point);
        AutoScaleMode = AutoScaleMode.None;
        Text = "OpenCode Go Usage";
        ClientSize = new Size(W, H);

        _anim.Tick += (_, _) =>
        {
            if (!_refreshing || !Visible)
            {
                _anim.Stop();
                return;
            }
            Invalidate();
        };
    }

    public void SetSnapshot(UsageSnapshot snap)
    {
        _snap = snap;
        _refreshing = false;
        _anim.Stop();
        if (snap.Ok)
            _statusLine = "Updated " + (snap.FetchedAt ?? DateTime.UtcNow).ToLocalTime().ToString("HH:mm:ss");
        else
            _statusLine = snap.Error ?? "Unavailable";
        Invalidate();
    }

    public void SetRefreshing()
    {
        _refreshing = true;
        _statusLine = "Refreshing…";
        if (Visible) _anim.Start();
        Invalidate();
    }

    public void StartTicking()
    {
        if (_refreshing && Visible) _anim.Start();
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _refreshing) _anim.Start(); else _anim.Stop();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _anim.Stop();
        base.OnFormClosed(e);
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

    private bool IsHit(Point p) =>
        _hitPin.Contains(p) || _hitRefresh.Contains(p) || _hitConsole.Contains(p)
        || _hitQuit.Contains(p) || _hitSettings.Contains(p);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || IsHit(e.Location)) return;
        // Drag the widget by its background when it is pinned.
        if (_pinned)
        {
            _dragging = true;
            _dragStart = Cursor.Position;
            _dragOrigin = Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            var now = Cursor.Position;
            Location = new Point(_dragOrigin.X + (now.X - _dragStart.X), _dragOrigin.Y + (now.Y - _dragStart.Y));
            return;
        }
        Cursor = IsHit(e.Location) ? Cursors.Hand : (_pinned ? Cursors.SizeAll : Cursors.Default);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging) Cursor = Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        bool wasDragging = _dragging;
        _dragging = false;
        if (e.Button != MouseButtons.Left) return;
        if (_hitPin.Contains(e.Location))
        {
            IsPinned = !IsPinned;
            PinnedChanged?.Invoke(IsPinned);
            return;
        }
        if (_hitRefresh.Contains(e.Location)) { RefreshRequested?.Invoke(); return; }
        if (_hitConsole.Contains(e.Location)) { OpenConsoleRequested?.Invoke(); return; }
        if (_hitSettings.Contains(e.Location)) { SettingsRequested?.Invoke(); return; }
        if (_hitQuit.Contains(e.Location)) { QuitRequested?.Invoke(); return; }
        // A plain click on the background closes the widget unless it is pinned.
        if (!IsPinned && !wasDragging) Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        g.Clear(BackColor);
        using (var borderPath = RoundedRect(new RectangleF(0.5f, 0.5f, ClientSize.Width - 1f, ClientSize.Height - 1f), CornerRadius))
        using (var borderPen = new Pen(Border, 1f))
            g.DrawPath(borderPen, borderPath);

        DrawWordmark(g);
        DrawRings(g);
        DrawTopButtons(g);
        DrawMonthReset(g);
        DrawFooter(g);
    }

    /// <summary>
    /// "OPENCODE GO" wordmark in a rail along the left edge, rotated -90° so it
    /// reads bottom-to-top. Centred both along the rail and across its width.
    /// </summary>
    private void DrawWordmark(Graphics g)
    {
        using var headerFont = new Font("Segoe UI", 7.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var headerBrush = new SolidBrush(Color.FromArgb(148, 163, 184));
        using var fmt = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap
        };

        // Manual letter spacing for a crisp, tiny wordmark.
        const string text = "OPENCODE GO";
        const float letterSpacing = 1.1f;
        const float wordSpace = 3.4f;
        var advances = new float[text.Length];
        float total = 0;
        for (int i = 0; i < text.Length; i++)
        {
            float w = text[i] == ' '
                ? wordSpace
                : g.MeasureString(text[i].ToString(), headerFont, 1000, fmt).Width;
            advances[i] = w;
            total += w;
            if (i < text.Length - 1) total += letterSpacing;
        }

        var hint = g.TextRenderingHint;
        var state = g.Save();
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType does not work on rotated text.
        g.TranslateTransform(RailW / 2f, ClientSize.Height / 2f);
        g.RotateTransform(-90f);
        float x = -total / 2f;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ')
            {
                // Local +x points up the screen and local +y points right after the rotation.
                g.DrawString(text[i].ToString(), headerFont, headerBrush,
                    new RectangleF(x, -10f, advances[i] + 2f, 20f), fmt);
            }
            x += advances[i] + (i < text.Length - 1 ? letterSpacing : 0);
        }
        g.Restore(state);
        g.TextRenderingHint = hint;
    }

    /// <summary>Tiny pin (always on screen) + refresh buttons in the top-right corner.</summary>
    private void DrawTopButtons(Graphics g)
    {
        const int size = 18;
        const int top = 3;
        const int right = 8;
        _hitRefresh = new Rectangle(ClientSize.Width - right - size, top, size, size);
        _hitPin = new Rectangle(_hitRefresh.X - size - 4, top, size, size);

        using var glyphFont = new Font("Segoe UI Symbol", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        // Refresh
        using (var hover = new SolidBrush(Color.FromArgb(30, 41, 59)))
        using (var path = RoundedRect(_hitRefresh, 5))
            g.FillPath(hover, path);
        using (var b = new SolidBrush(Color.FromArgb(203, 213, 225)))
            g.DrawString("↻", glyphFont, b, new RectangleF(_hitRefresh.X, _hitRefresh.Y - 1, _hitRefresh.Width, _hitRefresh.Height), fmt);

        // Pin: amber when pinned (always on screen), muted when not.
        using (var pinBg = new SolidBrush(_pinned ? Color.FromArgb(64, 48, 18) : Color.FromArgb(30, 41, 59)))
        using (var path = RoundedRect(_hitPin, 5))
            g.FillPath(pinBg, path);
        var pinColor = _pinned ? Color.FromArgb(251, 191, 36) : Color.FromArgb(148, 163, 184);
        using var pb = new SolidBrush(pinColor);
        using var pen = new Pen(pinColor, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        {
            // Pushpin glyph drawn with GDI+: head blob, shoulder line, needle.
            var p = _hitPin;
            float cx = p.X + p.Width / 2f;
            float cy = p.Y + p.Height / 2f;
            g.FillEllipse(pb, cx - 2.9f, cy - 4.4f, 5.8f, 5.6f);
            g.DrawLine(pen, cx - 2.2f, cy + 0.4f, cx + 2.2f, cy + 0.4f);
            g.DrawLine(pen, cx, cy + 0.6f, cx, cy + 4.8f);
        }
    }

    private void DrawRings(Graphics g)
    {
        int x = RingsLeft;
        DrawRing(g, x, RingTop, _snap.FiveHour, "5h", 0);
        x += RingSize + RingGap;
        DrawRing(g, x, RingTop, _snap.Week, "Week", 1);
        x += RingSize + RingGap;
        DrawRing(g, x, RingTop, _snap.Month, "Month", 2);
    }

    /// <summary>
    /// Colour by CURRENT usage (used %):
    /// green when used &lt; 15 (remaining &gt; 85), yellow 15..80, red above 80.
    /// </summary>
    private static Color RemainingColor(double remaining)
    {
        if (remaining > 85) return Color.FromArgb(74, 222, 128);  // green  (used < 15%)
        if (remaining >= 20) return Color.FromArgb(251, 191, 36); // yellow (used 15..80%)
        return Color.FromArgb(248, 113, 113);                     // red    (used > 80%)
    }

    private void DrawRing(Graphics g, int x, int y, MeterInfo? m, string label, int index)
    {
        var rect = new RectangleF(x, y, RingSize, RingSize);
        const float thick = 7f;
        var ring = new RectangleF(rect.X + thick / 2, rect.Y + thick / 2, rect.Width - thick, rect.Height - thick);

        using var trackPen = new Pen(Track, thick);
        g.DrawEllipse(trackPen, ring);

        bool ok = m != null;
        double pctUsed = ok ? m!.Percent : 0;
        double remaining = ok ? m!.RemainingPercent : 0;
        // Colour from remaining usage; the arc itself shows usage (fills as you spend).
        var accent = ok ? RemainingColor(remaining) : TextFaint;

        if (_refreshing)
        {
            // Indeterminate loading: replace the usage arc with orbiting comet arcs.
            DrawLoadingRing(g, ring, thick, index);
        }
        else if (ok && pctUsed > 0.35)
        {
            using var arcPen = new Pen(accent, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float sweep = (float)Math.Min(359.4, pctUsed * 3.6);
            g.DrawArc(arcPen, ring, -90f, sweep);
        }

        // Center value = CURRENT (used) %, white with a subtle tint in the label below.
        // Shrink slightly for "100%" so it always stays on one line inside the ring.
        string value = ok ? Math.Round(pctUsed) + "%" : "–";
        float pctSize = !ok ? 12f : value.Length >= 4 ? 11f : 14f;
        using (var pctFont = new Font("Segoe UI", pctSize, FontStyle.Bold, GraphicsUnit.Point))
        using (var pctBrush = new SolidBrush(!ok ? TextFaint : _refreshing ? TextDim : TextMain))
        using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            g.DrawString(value, pctFont, pctBrush, new RectangleF(rect.X, rect.Y - 1.5f, rect.Width, rect.Height), fmt);
        }

        // Label under the ring, tinted with the status colour.
        using var labelFont = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var labelBrush = new SolidBrush(ok && !_refreshing ? accent : TextDim);
        using var lfmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(label, labelFont, labelBrush,
            new RectangleF(x - 4, y + RingSize - 1, RingSize + 8, LabelBelow), lfmt);
    }

    /// <summary>
    /// Animated loading spinner used on each ring while a manual refresh is in
    /// flight: a bright arc with a fading comet tail orbits clockwise. The
    /// three rings are slightly staggered and breathe in arc length.
    /// </summary>
    private static void DrawLoadingRing(Graphics g, RectangleF ring, float thick, int index)
    {
        double now = Environment.TickCount64 / 1000.0;
        float head = (float)(now * 250.0 + index * 16.0) % 360f;
        float sweep = 82f + 20f * MathF.Sin((float)(now * 5.2) - index * 0.8f);

        using (var farPen = new Pen(LoadingTrailFar, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(farPen, ring, head - 61f, 30f);
        using (var nearPen = new Pen(LoadingTrailNear, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(nearPen, ring, head - 29f, 27f);
        using var arcPen = new Pen(LoadingAccent, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawArc(arcPen, ring, head, sweep);
    }

    /// <summary>
    /// Shows when the monthly allowance resets, in the user's local time.
    /// Reads <see cref="MeterInfo.ResetsAt"/> from the live snapshot so the date
    /// reflects the account's real billing/allowance period.
    /// </summary>
    private void DrawMonthReset(Graphics g)
    {
        if (!_snap.Ok || _snap.Month == null) return;

        const string prefix = "Month resets";
        string when;
        if (_snap.Month.ResetsAt is { } resetsAt)
        {
            when = resetsAt.ToLocalTime().ToString("MMM d, yyyy · h:mm tt", CultureInfo.InvariantCulture);
        }
        else
        {
            when = "time unavailable";
        }

        using var fmt = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };

        const float gap = 3.5f;
        float areaX = RingsLeft;
        float areaW = ClientSize.Width - RingsLeft - 8;

        // 7.5pt normally; shrink a touch only for the longest dates so the line
        // always fits between the rail and the right edge.
        float fontSize = 7.5f;
        var prefixFont = new Font("Segoe UI", fontSize, FontStyle.Regular, GraphicsUnit.Point);
        var whenFont = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point);
        float prefixW = g.MeasureString(prefix, prefixFont, 1000, fmt).Width;
        float whenW = g.MeasureString(when, whenFont, 1000, fmt).Width;
        float totalW = prefixW + gap + whenW;
        if (totalW > areaW)
        {
            float fitted = Math.Max(6.5f, fontSize * areaW / totalW);
            prefixFont.Dispose();
            whenFont.Dispose();
            prefixFont = new Font("Segoe UI", fitted, FontStyle.Regular, GraphicsUnit.Point);
            whenFont = new Font("Segoe UI", fitted, FontStyle.Bold, GraphicsUnit.Point);
            prefixW = g.MeasureString(prefix, prefixFont, 1000, fmt).Width;
            whenW = g.MeasureString(when, whenFont, 1000, fmt).Width;
            totalW = prefixW + gap + whenW;
        }

        using var prefixBrush = new SolidBrush(TextDim);
        using var whenBrush = new SolidBrush(TextMain);
        using (prefixFont)
        using (whenFont)
        {
            float startX = areaX + Math.Max(0, (areaW - totalW) / 2f);

            g.DrawString(prefix, prefixFont, prefixBrush,
                new RectangleF(startX, ResetTop, prefixW + 2, ResetH), fmt);
            g.DrawString(when, whenFont, whenBrush,
                new RectangleF(startX + prefixW + gap, ResetTop, whenW + 2, ResetH), fmt);
        }
    }

    /// <summary>Row of tiny text links under the rings: Settings · Console · Quit.</summary>
    private void DrawFooter(Graphics g)
    {
        int y = ClientSize.Height - 17;
        using var smallFont = new Font("Segoe UI", 7.5f, FontStyle.Regular, GraphicsUnit.Point);
        using var faint = new SolidBrush(TextFaint);
        using var link = new SolidBrush(Color.FromArgb(125, 211, 252));
        using var fmt = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };

        int h = 14;
        int right = ClientSize.Width - 8;

        // Quit (rightmost)
        var quitSize = g.MeasureString("Quit", smallFont);
        int quitW = (int)Math.Ceiling(quitSize.Width) + 2;
        _hitQuit = new Rectangle(right - quitW, y - 2, quitW, h);
        g.DrawString("Quit", smallFont, faint,
            new RectangleF(_hitQuit.X, _hitQuit.Y, _hitQuit.Width, _hitQuit.Height), fmt);

        // Console (left of Quit)
        var consoleSize = g.MeasureString("Console", smallFont);
        int consoleW = (int)Math.Ceiling(consoleSize.Width) + 2;
        _hitConsole = new Rectangle(_hitQuit.X - 5 - consoleW, y - 2, consoleW, h);
        g.DrawString("Console", smallFont, link,
            new RectangleF(_hitConsole.X, _hitConsole.Y, _hitConsole.Width, _hitConsole.Height), fmt);

        // Settings (left of Console)
        var settingsSize = g.MeasureString("Settings", smallFont);
        int settingsW = (int)Math.Ceiling(settingsSize.Width) + 2;
        _hitSettings = new Rectangle(_hitConsole.X - 5 - settingsW, y - 2, settingsW, h);
        g.DrawString("Settings", smallFont, link,
            new RectangleF(_hitSettings.X, _hitSettings.Y, _hitSettings.Width, _hitSettings.Height), fmt);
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
