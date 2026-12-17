using System.Text;

namespace OpenCodeGoWidget;

/// <summary>
/// Resolves the OpenCode Console OAuth credential. OpenCode v2 keeps it in the
/// `credential` table of ~/.local/share/opencode/opencode.db (integration_id
/// 'opencode', active = 1). The token is never refreshed or rewritten here.
///
/// SQLite is read through a tiny PowerShell helper that P/Invokes the Windows
/// shipped sqlite3.dll (present in System32 since Windows 10 1511) — no NuGet
/// dependency, no extra runtime bundled with the widget.
/// </summary>
internal static class AuthSource
{
    public const string DefaultServer = "https://opencode.ai/console";

    internal sealed class Credential
    {
        public string Access { get; set; } = "";
        public string Server { get; set; } = DefaultServer;
        public long ExpiresMs { get; set; }
        public string? OrgID { get; set; }
        public string? OrgName { get; set; }
        public string? Email { get; set; }
        public string? ExpiredReason { get; set; }

        public bool IsExpired => ExpiresMs > 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= ExpiresMs;
    }

    public static string DbPath
    {
        get
        {
            var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(data))
                return Path.Combine(data, "opencode", "opencode.db");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "share", "opencode", "opencode.db");
        }
    }

    private static string? _cachedRaw;
    private static DateTime _cachedRawAt = DateTime.MinValue;

    public static Credential? Load()
    {
        var db = DbPath;
        if (!File.Exists(db)) return null;

        // Re-read the DB at most every 2s (the popup refresh can call twice).
        var now = DateTime.UtcNow;
        string? raw;
        if (_cachedRaw != null && (now - _cachedRawAt).TotalSeconds < 2)
        {
            raw = _cachedRaw;
        }
        else
        {
            raw = ReadCredentialValue(db);
            _cachedRaw = raw;
            _cachedRawAt = now;
        }
        if (string.IsNullOrWhiteSpace(raw)) return null;

        try
        {
            var rawValue = raw.Trim();
            if (rawValue.StartsWith("\""))
            {
                try { rawValue = System.Text.Json.JsonSerializer.Deserialize<string>(rawValue) ?? rawValue; } catch { }
            }
            using var doc = System.Text.Json.JsonDocument.Parse(rawValue);
            var root = doc.RootElement;
            var cred = new Credential();
            if (root.TryGetProperty("access", out var access) && access.ValueKind == System.Text.Json.JsonValueKind.String)
                cred.Access = access.GetString() ?? "";
            if (root.TryGetProperty("expires", out var exp))
            {
                if (exp.ValueKind == System.Text.Json.JsonValueKind.Number && exp.TryGetInt64(out var n)) cred.ExpiresMs = n;
                else if (exp.ValueKind == System.Text.Json.JsonValueKind.String && long.TryParse(exp.GetString(), out var s)) cred.ExpiresMs = s;
            }
            if (root.TryGetProperty("metadata", out var meta) && meta.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (meta.TryGetProperty("server", out var sv) && sv.ValueKind == System.Text.Json.JsonValueKind.String)
                    cred.Server = (sv.GetString() ?? DefaultServer).TrimEnd('/');
                if (meta.TryGetProperty("orgID", out var org) && org.ValueKind == System.Text.Json.JsonValueKind.String) cred.OrgID = org.GetString();
                if (meta.TryGetProperty("orgName", out var orgN) && orgN.ValueKind == System.Text.Json.JsonValueKind.String) cred.OrgName = orgN.GetString();
                if (meta.TryGetProperty("email", out var em) && em.ValueKind == System.Text.Json.JsonValueKind.String) cred.Email = em.GetString();
            }
            if (string.IsNullOrWhiteSpace(cred.Access)) return null;
            if (cred.IsExpired)
                cred.ExpiredReason = "OpenCode console session expired — run `opencode` and sign in again";
            return cred;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadCredentialValue(string dbPath)
    {
        var scriptPath = Path.Combine(Path.GetTempPath(), "opencodegowidget_sqlite.ps1");
        try
        {
            File.WriteAllText(scriptPath, PsScript, Encoding.UTF8);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -DbFile \"" + dbPath + "\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return null;
            var stdout = p.StandardOutput.ReadToEnd();
            // Must drain stderr or the child can deadlock on a full pipe.
            _ = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(true); } catch { }
                return null;
            }
            return string.IsNullOrWhiteSpace(stdout) ? null : stdout.Trim();
        }
        catch
        {
            return null;
        }
    }

    private const string PsScript = """
param([Parameter(Mandatory=$true)][string]$DbFile)
$ErrorActionPreference = 'Stop'
$code = @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class Sqlite3Reader {
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nByte, out IntPtr stmt, out IntPtr tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_column_bytes(IntPtr stmt, int iCol);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    public static string ReadValue(string path, string sql) {
        IntPtr db;
        int rc = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + ((char)0)), out db, 1, IntPtr.Zero);
        if (rc != 0) { return ""; }
        try {
            IntPtr stmt; IntPtr tail;
            byte[] q = Encoding.UTF8.GetBytes(sql + ((char)0));
            rc = sqlite3_prepare_v2(db, q, q.Length, out stmt, out tail);
            if (rc != 0) { return ""; }
            try {
                rc = sqlite3_step(stmt);
                if (rc != 100) { return ""; }
                IntPtr txt = sqlite3_column_text(stmt, 0);
                int n = sqlite3_column_bytes(stmt, 0);
                if (txt == IntPtr.Zero || n <= 0) { return ""; }
                byte[] buf = new byte[n];
                Marshal.Copy(txt, buf, 0, n);
                return Encoding.UTF8.GetString(buf);
            } finally { sqlite3_finalize(stmt); }
        } finally { sqlite3_close(db); }
    }
}
"@
Add-Type -TypeDefinition $code -Language CSharp
$sql = "select value from credential where integration_id = 'opencode' and active = 1 order by time_updated desc limit 1"
$v = [Sqlite3Reader]::ReadValue($DbFile, $sql)
if ([string]::IsNullOrEmpty($v)) { exit 2 }
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
[Console]::Out.Write($v)
""";
}
