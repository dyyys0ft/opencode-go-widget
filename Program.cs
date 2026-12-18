using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace OpenCodeGoWidget;

internal static class Program
{
    internal static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenCodeGoWidget", "widget.log");

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        }
        catch { }
        Log("Starting OpenCode Go Widget" + (args.Length > 0 ? " args=" + string.Join(" ", args) : ""));

        var openPopupOnStart = args.Any(a => a.Equals("--popup", StringComparison.OrdinalIgnoreCase));
        var ctx = new TrayContext(openPopupOnStart);
        Application.Run(ctx);
    }

    internal static void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
        }
        catch { }
    }
}

/// <summary>Owns the tray icon, the polling timer and the popup window.</summary>
internal sealed class TrayContext : ApplicationContext
{
    private const int PollMs = 60_000;
    private const int ManualRefreshMinSpinMs = 700;

    private readonly NotifyIcon _tray;
    private readonly PopupForm _popup;
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = PollMs };
    private readonly System.Windows.Forms.Timer _retry = new() { Interval = 60_000 };
    private readonly Icon _staticIcon;
    private readonly ContextMenuStrip _menu;

    private UsageSnapshot _snap = UsageSnapshot.Empty;
    private CancellationTokenSource? _inflight;
    private bool _fetching;
    private long _refreshSpinUntil;
    private long _popupShownAt;
    private AppConfig _cfg = new();
    private GoUsageClient _client = null!;
    private readonly bool _openPopupOnStart;

    public TrayContext(bool openPopupOnStart = false)
    {
        _openPopupOnStart = openPopupOnStart;
        _cfg = AppConfig.Load();
        _client = new GoUsageClient(_cfg);
        _tray = new NotifyIcon { Text = "OpenCode Go usage", Visible = false };
        _popup = new PopupForm();
        _popup.FormClosing += (_, e) =>
        {
            // Hide instead of close so the popup can be reused; the app only
            // exits through the tray menu or the Quit link inside the popup.
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                _popup.Hide();
            }
        };
        _popup.RefreshRequested += () => _ = FetchAsync(showPopup: false, manualRefresh: true);
        _popup.OpenConsoleRequested += () => OpenUrl("https://opencode.ai/console/go");
        _popup.SettingsRequested += OpenSettings;
        _popup.QuitRequested += () => ExitThread();
        _popup.PinnedChanged += _ => PersistPinState();
        _popup.Move += (_, _) =>
        {
            if (_popup.IsPinned && _popup.Visible)
            {
                _cfg.WidgetX = _popup.Left;
                _cfg.WidgetY = _popup.Top;
            }
        };
        _popup.Deactivate += (_, _) =>
        {
            // A pinned widget stays on screen; an unpinned one hides on blur.
            if (!_popup.Visible || _popup.IsPinned) return;
            // Ignore the deactivate that fires right after Show() from the
            // tray click (the tray still owns activation for a moment).
            if (Environment.TickCount64 - _popupShownAt < 400) return;
            Program.Log("Deactivate -> hiding popup");
            _popup.Hide();
        };

        // Restore pinned state from the previous session.
        _popup.IsPinned = _cfg.Pinned;
        Program.Log("Startup pin state = " + _popup.IsPinned);

        _menu = BuildMenu();
        _tray.ContextMenuStrip = _menu;
        _tray.MouseClick += (_, e) =>
        {
            Program.Log($"Tray click: button={e.Button} pos={Cursor.Position}");
            if (e.Button == MouseButtons.Left) TogglePopup();
            else if (e.Button == MouseButtons.Right) _menu.Show(Cursor.Position);
        };

        _staticIcon = IconFromBitmap(IconRenderer.Render(32, UsageSnapshot.Empty));
        _tray.Icon = _staticIcon;
        _tray.Visible = true;

        // Windows 11 hides new tray icons in the overflow flyout by default.
        // Promote this exe into the always-visible list, then re-show the icon
        // so the change takes effect for this session right away.
        var promoteTimer = new System.Windows.Forms.Timer { Interval = 1200 };
        promoteTimer.Tick += (_, _) =>
        {
            promoteTimer.Stop();
            promoteTimer.Dispose();
            TrayPromoter.PromoteCurrentExecutable();
            try
            {
                _tray.Visible = false;
                _tray.Visible = true;
            }
            catch { }
        };
        promoteTimer.Start();

        _poll.Tick += (_, _) => _ = FetchAsync(showPopup: false);
        _retry.Tick += (_, _) =>
        {
            _retry.Stop();
            _ = FetchAsync(showPopup: false);
        };
        _poll.Start();

        // First fetch immediately; ui is ready after Application.Run starts.
        Application.Idle += OnFirstIdle;
    }

    private bool _firstIdleDone;
    private void OnFirstIdle(object? sender, EventArgs e)
    {
        if (_firstIdleDone) return;
        _firstIdleDone = true;
        Application.Idle -= OnFirstIdle;
        _ = FetchAsync(showPopup: false);
        if (_openPopupOnStart || _cfg.Pinned)
        {
            var showTimer = new System.Windows.Forms.Timer { Interval = 900 };
            showTimer.Tick += (_, _) =>
            {
                showTimer.Stop();
                showTimer.Dispose();
                if (_cfg.Pinned) ShowPinnedAtStartup();
                else ShowPopup();
                // Refresh the snapshot right after showing so the rings have live values.
                _ = FetchAsync(showPopup: false);
            };
            showTimer.Start();
        }
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show usage", null, (_, _) => ShowPopup());
        menu.Items.Add("Refresh now", null, (_, _) => _ = FetchAsync(showPopup: false, manualRefresh: true));
        menu.Items.Add("Pin widget on screen", null, (_, _) => TogglePin());
        menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open OpenCode Console", null, (_, _) => OpenUrl("https://opencode.ai/console/go"));
        menu.Items.Add("Open widget log", null, (_, _) => OpenUrl(Program.LogPath));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());
        return menu;
    }

    private void ShowPopup()
    {
        Program.Log("ShowPopup begin");
        _popup.SetSnapshot(_snap);
        PositionPopup();
        _popupShownAt = Environment.TickCount64;
        _popup.Show();
        _popup.Activate();
        _popup.StartTicking();
        Program.Log($"ShowPopup visible={_popup.Visible} rect={_popup.Bounds} pinned={_popup.IsPinned}");
    }

    private void ShowPinnedAtStartup()
    {
        if (!_cfg.Pinned) return;
        _popup.SetSnapshot(_snap);
        PositionPopup();
        _popup.Show();
        _popup.StartTicking();
        Program.Log($"Pinned widget shown at {_popup.Bounds}");
    }

    private void TogglePin()
    {
        _popup.IsPinned = !_popup.IsPinned;
        PersistPinState();
        if (_popup.IsPinned)
        {
            if (!_popup.Visible) { PositionPopup(); _popup.Show(); _popup.StartTicking(); }
        }
        else
        {
            _popup.Hide();
        }
    }

    private void TogglePopup()
    {
        if (_popup.Visible) { _popup.Hide(); return; }
        ShowPopup();
    }

    private void PositionPopup()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        // Prefer remembering a pinned position; otherwise dock just above the tray.
        if (_cfg.WidgetX.HasValue && _cfg.WidgetY.HasValue)
        {
            int px = Math.Clamp(_cfg.WidgetX.Value, area.Left + 4, area.Right - _popup.Width - 4);
            int py = Math.Clamp(_cfg.WidgetY.Value, area.Top + 4, area.Bottom - _popup.Height - 4);
            _popup.Location = new Point(px, py);
            return;
        }
        int x = area.Right - _popup.Width - 8;
        // Default: sit just above the taskbar on the right (tray area).
        int y = area.Bottom - _popup.Height - 8;
        if (y < area.Top + 8) y = area.Top + 8;
        _popup.Location = new Point(x, y);
    }

    private void OpenSettings()
    {
        if (_popup.Visible) _popup.Hide();
        using var dlg = new SettingsForm(_cfg);
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            _cfg = dlg.Result;
            _cfg.Save();
            _client = new GoUsageClient(_cfg);
            Program.Log("Settings saved (apiKey=" + (_cfg.HasApiKey ? "set" : "none") + ", local=" + _cfg.UseLocalOpenCode + ")");
            _ = FetchAsync(showPopup: false);
        }
    }

    private void PersistPinState()
    {
        _cfg.Pinned = _popup.IsPinned;
        if (_popup.IsPinned)
        {
            _cfg.WidgetX = _popup.Left;
            _cfg.WidgetY = _popup.Top;
        }
        else
        {
            _cfg.WidgetX = null;
            _cfg.WidgetY = null;
        }
        _cfg.Save();
        Program.Log($"Widget pinned={_cfg.Pinned} at {_cfg.WidgetX},{_cfg.WidgetY}");
    }

    private async Task FetchAsync(bool showPopup, bool manualRefresh = false)
    {
        if (manualRefresh || showPopup)
        {
            // Show the ring loading animation immediately, even if a fetch is
            // already in flight. Keep it up long enough to be visible when the
            // request finishes almost instantly.
            _refreshSpinUntil = Environment.TickCount64 + ManualRefreshMinSpinMs;
            _popup.SetRefreshing();
        }

        if (_fetching) return;
        _fetching = true;
        _inflight?.Cancel();
        _inflight = new CancellationTokenSource();
        var ct = _inflight.Token;
        if (showPopup) ShowPopup();
        try
        {
            var snap = await _client.FetchAsync(ct);

            // Let the spinners complete their minimum visible run before
            // swapping in the fresh numbers; a second click extends it.
            long remainingMs;
            while ((remainingMs = _refreshSpinUntil - Environment.TickCount64) > 0)
                await Task.Delay((int)Math.Min(remainingMs, 50), ct);

            _snap = snap;
            ApplySnapshot(snap);
            if (!snap.Ok)
            {
                Program.Log("Fetch failed: " + snap.Error);
                _retry.Stop();
                _retry.Start();
            }
            else
            {
                _retry.Stop();
            }
        }
        catch (OperationCanceledException)
        {
            // superseded
        }
        catch (Exception ex)
        {
            Program.Log("Fetch exception: " + ex.Message);
            _snap = new UsageSnapshot { Ok = false, Error = ex.Message };
            ApplySnapshot(_snap);
        }
        finally
        {
            _fetching = false;
            // Always end the loading state, even if the popup is hidden or the
            // fetch failed/cancelled, so the rings can never stay stuck spinning.
            _popup.SetSnapshot(_snap);
        }
    }

    private void ApplySnapshot(UsageSnapshot snap)
    {
        try
        {
            using var bmp = IconRenderer.Render(32, snap);
            var newIcon = IconFromBitmap(bmp);
            var old = _tray.Icon;
            _tray.Icon = newIcon;
            // Keep the old icon alive for a moment then dispose it after the shell switch.
            if (old != null && !ReferenceEquals(old, newIcon))
            {
                var timer = new System.Windows.Forms.Timer { Interval = 2000 };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    timer.Dispose();
                    try { old.Dispose(); } catch { }
                };
                timer.Start();
            }
            _tray.Text = BuildTooltip(snap);
        }
        catch (Exception ex)
        {
            Program.Log("ApplySnapshot: " + ex.Message);
        }
    }

    private static string BuildTooltip(UsageSnapshot snap)
    {
        if (!snap.Ok) return "OpenCode Go — " + (snap.Error ?? "unavailable");
        var parts = new List<string>();
        if (snap.FiveHour != null) parts.Add($"5h {Math.Round(snap.FiveHour.RemainingPercent)}% left");
        if (snap.Week != null) parts.Add($"Wk {Math.Round(snap.Week.RemainingPercent)}% left");
        if (snap.Month != null) parts.Add($"Mo {Math.Round(snap.Month.RemainingPercent)}% left");
        var text = "OpenCode Go · " + string.Join(" · ", parts);
        // NotifyIcon.Text is limited to 63 chars on legacy shells.
        return text.Length <= 63 ? text : text[..63];
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Program.Log("OpenUrl failed: " + ex.Message);
        }
    }

    private static Icon IconFromBitmap(Bitmap bmp)
    {
        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _poll.Stop(); _retry.Stop();
            _poll.Dispose(); _retry.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _popup.Dispose();
            _staticIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
