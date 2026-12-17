using System.Diagnostics;
using System.Text;

namespace OpenCodeGoWidget;

/// <summary>
/// Makes sure the tray icon is shown on the taskbar (not hidden behind the
/// overflow chevron): adds this exe to the per-user NotifyIconSettings
/// IsPromoted registry list and re-notifies the shell. Best effort — a failure
/// here never affects the widget itself.
/// </summary>
internal static class TrayPromoter
{
    private const string NotifyIconKey = @"HKCU\Control Panel\NotifyIconSettings";

    public static void PromoteCurrentExecutable()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            var exeLower = exe.ToLowerInvariant();
            var exeName = Path.GetFileNameWithoutExtension(exe) + ".dll";

            // 1. Find an existing subkey whose ExecutablePath points at this exe.
            string? targetKey = null;
            using (var p = new Process())
            {
                p.StartInfo = new ProcessStartInfo
                {
                    FileName = "reg.exe",
                    Arguments = "query \"" + NotifyIconKey + "\" /s /f \"ExecutablePath\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                p.Start();
                var output = p.StandardOutput.ReadToEnd();
                _ = p.StandardError.ReadToEnd();
                p.WaitForExit(8000);

                string? currentKey = null;
                foreach (var raw in output.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase))
                    {
                        currentKey = line;
                        continue;
                    }
                    int idx = line.IndexOf("ExecutablePath", StringComparison.OrdinalIgnoreCase);
                    if (idx < 0 || currentKey == null) continue;
                    // Value: ExecutablePath    REG_SZ    C:\...\OpenCodeGoWidget.exe
                    var parts = line.Split(new[] { "REG_SZ" }, StringSplitOptions.None);
                    if (parts.Length < 2) continue;
                    var path = parts[1].Trim();
                    if (string.Equals(path, exe, StringComparison.OrdinalIgnoreCase) ||
                        path.ToLowerInvariant().EndsWith("\\" + exeLower, StringComparison.Ordinal))
                    {
                        targetKey = currentKey;
                        break;
                    }
                }
            }

            if (targetKey == null)
            {
                // The shell hasn't written an entry for us yet. Force it to create
                // one by toggling the icon off and on, then retry shortly after.
                Program.Log("NotifyIconSettings: no entry for " + exe + " yet");
                return;
            }

            // 2. Set IsPromoted = 1 in that key.
            using (var p = new Process())
            {
                p.StartInfo = new ProcessStartInfo
                {
                    FileName = "reg.exe",
                    Arguments = "add \"" + targetKey + "\" /v IsPromoted /t REG_DWORD /d 1 /f",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                p.Start();
                _ = p.StandardOutput.ReadToEnd();
                var err = p.StandardError.ReadToEnd();
                p.WaitForExit(8000);
                if (p.ExitCode != 0) Program.Log("IsPromoted reg add failed: " + err.Trim());
            }

            // 3. Tell the shell to re-read the tray layout.
            try { NotifyShell(); } catch { }
            Program.Log("Promoted tray icon via " + targetKey);
        }
        catch (Exception ex)
        {
            Program.Log("TrayPromoter: " + ex.Message);
        }
    }

    // Broadcast "TaskbarCreated" so Explorer re-registers notification icons.
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendNotifyMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static void NotifyShell()
    {
        var msg = RegisterWindowMessageW("TaskbarCreated");
        if (msg == 0) return;
        SendNotifyMessageW(new IntPtr(0xffff), msg, IntPtr.Zero, IntPtr.Zero);
    }
}
