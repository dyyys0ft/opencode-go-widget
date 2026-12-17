using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace OpenCodeGoWidget;

/// <summary>Draws the tray icon: a rounded tile with a ring gauge for the 5h allowance.</summary>
internal static class IconRenderer
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LOGFONTW
    {
        public int Height;
        public int Width;
        public int Escapement;
        public int Orientation;
        public int Weight;
        public byte Italic;
        public byte Underline;
        public byte StrikeOut;
        public byte Charset;
        public byte OutPrecision;
        public byte ClipPrecision;
        public byte Quality;
        public byte PitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFontIndirectW(ref LOGFONTW lf);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private static Font? MakeFont(float px)
    {
        IntPtr h = IntPtr.Zero;
        try
        {
            var lf = new LOGFONTW
            {
                Height = -(int)Math.Round(px),
                Weight = 700,
                FaceName = "Segoe UI",
                Quality = 5,       // CLEARTYPE_QUALITY
                Charset = 1        // DEFAULT_CHARSET
            };
            h = CreateFontIndirectW(ref lf);
            if (h == IntPtr.Zero) return null;
            return Font.FromHfont(h);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (h != IntPtr.Zero) DeleteObject(h);
        }
    }

    public static Color StatusColor(double percent, bool ok = true)
    {
        if (!ok) return Color.FromArgb(148, 163, 184); // slate-400
        // Colour is driven by REMAINING usage: green > 85%, yellow 85..20%, red < 20%.
        double remaining = 100 - percent;
        if (remaining > 85) return Color.FromArgb(74, 222, 128);  // green-400
        if (remaining >= 20) return Color.FromArgb(251, 191, 36); // amber-400
        return Color.FromArgb(248, 113, 113);                     // red-400
    }

    /// <summary>Render the icon at <paramref name="size"/> px using the current status.</summary>
    public static Bitmap Render(int size, UsageSnapshot snap)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        bool ok = snap.Ok && snap.FiveHour != null;
        double pct = ok ? snap.FiveHour!.Percent : 0;
        var accent = StatusColor(pct, ok);

        float s = size;
        float pad = s * 0.06f;
        float thick = s * 0.13f;

        // Dark rounded tile
        var tile = new RectangleF(pad, pad, s - 2 * pad, s - 2 * pad);
        float radius = s * 0.26f;
        using (var path = RoundedRect(tile, radius))
        using (var tileBrush = new SolidBrush(Color.FromArgb(18, 22, 30)))
        {
            g.FillPath(tileBrush, path);
            using var tilePen = new Pen(Color.FromArgb(52, 64, 84), Math.Max(1f, s * 0.02f));
            g.DrawPath(tilePen, path);
        }

        // Ring gauge: track + arc
        float inset = pad + thick * 0.55f;
        var ringRect = new RectangleF(inset, inset, s - 2 * inset, s - 2 * inset);
        using (var trackPen = new Pen(Color.FromArgb(48, 58, 74), thick) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawEllipse(trackPen, ringRect);
        }
        if (ok && pct > 0.35)
        {
            using var arcPen = new Pen(accent, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float sweep = (float)Math.Min(359.4, pct * 3.6);
            g.DrawArc(arcPen, ringRect, -90f, sweep);
        }

        // Center label: remaining % for the 5h window (the fast meter)
        string text = ok ? Math.Round(100 - pct).ToString("0") : "–";
        float textPx = s * (text.Length >= 3 ? 0.3f : 0.4f);
        using var font = MakeFont(textPx) ?? new Font("Segoe UI", textPx, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(ok ? Color.FromArgb(235, 241, 250) : Color.FromArgb(148, 163, 184));
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        var textRect = new RectangleF(0, -s * 0.02f, s, s);
        g.DrawString(text, font, textBrush, textRect, fmt);

        return bmp;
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
