using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace OpenCodeGoWidget;

/// <summary>Fetches the Go subscription usage meters from the OpenCode Console.</summary>
internal sealed class GoUsageClient
{
    private static readonly HttpClient Http = CreateClient();
    private readonly AppConfig _cfg;

    public GoUsageClient(AppConfig cfg)
    {
        _cfg = cfg;
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("accept", "application/json");
        // Never send a bot-like default agent; Cloudflare rejects it with Error 1010.
        client.DefaultRequestHeaders.TryAddWithoutValidation("user-agent",
            "opencode/1.0 (Windows NT 10.0; Win64; x64) OpenCodeGoWidget/1.0");
        return client;
    }

    /// <summary>Fetch from the best source available: explicit API key first, then the local OpenCode login.</summary>
    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct = default)
    {
        if (_cfg.HasApiKey)
        {
            var viaKey = await FetchWithApiKeyAsync(_cfg.ApiKey!.Trim(), ct).ConfigureAwait(false);
            if (viaKey.Ok) return viaKey;
            // Fall through to the local OpenCode login if the key was rejected.
            if (!_cfg.UseLocalOpenCode) return viaKey;
            var viaLogin = await FetchWithLocalLoginAsync(ct).ConfigureAwait(false);
            return viaLogin.Ok ? viaLogin : viaKey;
        }
        return await FetchWithLocalLoginAsync(ct).ConfigureAwait(false);
    }

    private async Task<UsageSnapshot> FetchWithLocalLoginAsync(CancellationToken ct)
    {
        var cred = AuthSource.Load();
        if (cred == null)
        {
            return new UsageSnapshot
            {
                Ok = false,
                FetchedAt = DateTime.UtcNow,
                Error = "No OpenCode credential found. Add your OpenCode Go API key in Settings, or run `opencode` once to sign in."
            };
        }
        if (cred.IsExpired)
        {
            return new UsageSnapshot
            {
                Ok = false,
                FetchedAt = DateTime.UtcNow,
                Error = cred.ExpiredReason
            };
        }

        var url = cred.Server.TrimEnd('/') + "/api/go/status";
        var snap = await GetStatusAsync(url, cred.Access, cred.OrgID, ct).ConfigureAwait(false);
        if (snap.Ok) snap.AccountLabel = cred.OrgName ?? cred.Email;
        return snap;
    }

    /// <summary>
    /// Public OpenCode Go usage API: GET https://opencode.ai/zen/go/v1/usage with
    /// `Authorization: Bearer &lt;api-key&gt;`. Returns rolling (5h), weekly and monthly
    /// percent + resetsAt. This is the same endpoint OpenCode/CodexBar use.
    /// </summary>
    private async Task<UsageSnapshot> FetchWithApiKeyAsync(string apiKey, CancellationToken ct)
    {
        var baseUrl = (_cfg.ApiBase ?? "").Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = "https://opencode.ai";
        var url = baseUrl + "/zen/go/v1/usage";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("authorization", "Bearer " + apiKey);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                return new UsageSnapshot
                {
                    Ok = false, FetchedAt = DateTime.UtcNow,
                    Error = "API key rejected (" + (int)resp.StatusCode + "). Check the key in Settings."
                };
            }
            if (!resp.IsSuccessStatusCode)
            {
                string? message = null;
                try
                {
                    var e = JsonSerializer.Deserialize<RawError>(body);
                    message = e?.Message ?? e?.Error ?? e?.Tag;
                }
                catch { }
                return new UsageSnapshot
                {
                    Ok = false, FetchedAt = DateTime.UtcNow,
                    Error = "OpenCode API returned " + (int)resp.StatusCode + (string.IsNullOrWhiteSpace(message) ? "" : " — " + message)
                };
            }
            if (body.TrimStart().StartsWith("<", StringComparison.Ordinal))
            {
                return new UsageSnapshot { Ok = false, FetchedAt = DateTime.UtcNow, Error = "API returned HTML instead of JSON." };
            }

            var snap = UsageParser.ParseApiKeyUsage(body);
            snap.AccountLabel = "API key";
            return snap;
        }
        catch (TaskCanceledException)
        {
            return new UsageSnapshot { Ok = false, FetchedAt = DateTime.UtcNow, Error = "Request timed out." };
        }
        catch (Exception ex)
        {
            return new UsageSnapshot { Ok = false, FetchedAt = DateTime.UtcNow, Error = "Network error: " + ex.Message };
        }
    }

    /// <summary>GET the Console go/status JSON (OAuth access token with x-org-id).</summary>
    private static async Task<UsageSnapshot> GetStatusAsync(string url, string accessToken, string? orgId, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("authorization", "Bearer " + accessToken);
            if (!string.IsNullOrWhiteSpace(orgId))
                req.Headers.TryAddWithoutValidation("x-org-id", orgId);

            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                return new UsageSnapshot
                {
                    Ok = false, FetchedAt = DateTime.UtcNow,
                    Error = "Console rejected the session (" + (int)resp.StatusCode + "). Run `opencode` to sign in again."
                };
            }
            if (!resp.IsSuccessStatusCode)
            {
                string? message = null;
                try
                {
                    var e = JsonSerializer.Deserialize<RawError>(body);
                    message = e?.Message ?? e?.Error ?? e?.Tag;
                }
                catch { }
                return new UsageSnapshot
                {
                    Ok = false, FetchedAt = DateTime.UtcNow,
                    Error = "Console returned " + (int)resp.StatusCode + (string.IsNullOrWhiteSpace(message) ? "" : " — " + message)
                };
            }
            if (body.TrimStart().StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||
                body.TrimStart().StartsWith("<html", StringComparison.OrdinalIgnoreCase))
            {
                return new UsageSnapshot
                {
                    Ok = false, FetchedAt = DateTime.UtcNow,
                    Error = "Console returned HTML instead of JSON — session may need re-login."
                };
            }

            var snap = UsageParser.Parse(body);
            if (snap.FiveHour == null && snap.Week == null && snap.Month == null)
            {
                snap.Ok = false;
                snap.Error = "No Go subscription meters in the response (plan may be inactive).";
            }
            return snap;
        }
        catch (TaskCanceledException)
        {
            return new UsageSnapshot { Ok = false, FetchedAt = DateTime.UtcNow, Error = "Request timed out." };
        }
        catch (Exception ex)
        {
            return new UsageSnapshot { Ok = false, FetchedAt = DateTime.UtcNow, Error = "Network error: " + ex.Message };
        }
    }
}
