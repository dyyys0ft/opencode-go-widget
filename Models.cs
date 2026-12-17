using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenCodeGoWidget;

public sealed class MeterInfo
{
    public long Used { get; set; }
    public long Limit { get; set; }
    public DateTime? StartsAt { get; set; }
    public DateTime? ResetsAt { get; set; }

    public double Percent => Limit > 0 ? Math.Clamp(Used * 100.0 / Limit, 0, 100) : 0;
    public double Fraction => Limit > 0 ? Math.Clamp((double)Used / Limit, 0, 1) : 0;
    public double RemainingPercent => Math.Max(0, 100 - Percent);
}

public sealed class UsageSnapshot
{
    public static UsageSnapshot Empty { get; } = new();

    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Product { get; set; }
    public DateTime? FetchedAt { get; set; }
    public DateTime? AccessEndsAt { get; set; }
    public DateTime? TermEndsAt { get; set; }
    public bool CancelAtPeriodEnd { get; set; }
    public string? BillingPeriod { get; set; }
    public string? AccountLabel { get; set; }
    public MeterInfo? FiveHour { get; set; }
    public MeterInfo? Week { get; set; }
    public MeterInfo? Month { get; set; }

    [JsonIgnore]
    public IEnumerable<MeterInfo> Meters
    {
        get
        {
            if (FiveHour != null) yield return FiveHour;
            if (Week != null) yield return Week;
            if (Month != null) yield return Month;
        }
    }

    [JsonIgnore]
    public MeterInfo? MostUsed => Meters.OrderByDescending(m => m.Percent).FirstOrDefault();

    [JsonIgnore]
    public string MostUsedLabel
    {
        get
        {
            if (FiveHour == null) return "";
            if (MostUsed == null || ReferenceEquals(MostUsed, FiveHour)) return "5h";
            if (Week != null && ReferenceEquals(MostUsed, Week)) return "Wk";
            return "Mo";
        }
    }

    [JsonIgnore]
    public string PlanDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Product)) return "OpenCode Go";
            return Product.Trim().ToLowerInvariant() switch
            {
                "go" => "OpenCode Go",
                "go-plus" or "goplus" or "go_plus" => "OpenCode Go Plus",
                _ => "OpenCode " + Product
            };
        }
    }
}

internal sealed class RawStatus
{
    [JsonPropertyName("product")] public string? Product { get; set; }
    [JsonPropertyName("billingMonths")] public int? BillingMonths { get; set; }
    [JsonPropertyName("termEndsAt")] public string? TermEndsAt { get; set; }
    [JsonPropertyName("cancelAtPeriodEnd")] public bool CancelAtPeriodEnd { get; set; }
    [JsonPropertyName("access")] public RawAccess? Access { get; set; }
}

internal sealed class RawAccess
{
    [JsonPropertyName("startsAt")] public string? StartsAt { get; set; }
    [JsonPropertyName("endsAt")] public string? EndsAt { get; set; }
    [JsonPropertyName("cancelAtPeriodEnd")] public bool CancelAtPeriodEnd { get; set; }
    [JsonPropertyName("meters")] public RawMeters? Meters { get; set; }
}

internal sealed class RawMeters
{
    [JsonPropertyName("fiveHour")] public RawMeter? FiveHour { get; set; }
    [JsonPropertyName("week")] public RawMeter? Week { get; set; }
    [JsonPropertyName("month")] public RawMeter? Month { get; set; }
}

internal sealed class RawMeter
{
    [JsonPropertyName("startsAt")] public string? StartsAt { get; set; }
    [JsonPropertyName("resetsAt")] public string? ResetsAt { get; set; }
    [JsonPropertyName("limitMicroCents")] public string? LimitMicroCents { get; set; }
    [JsonPropertyName("usedMicroCents")] public string? UsedMicroCents { get; set; }
}

internal sealed class RawError
{
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("_tag")] public string? Tag { get; set; }
}

internal static class UsageParser
{
    public static UsageSnapshot Parse(string json)
    {
        var raw = JsonSerializer.Deserialize<RawStatus>(json);
        if (raw == null) throw new JsonException("Empty status response");

        var snap = new UsageSnapshot
        {
            Ok = true,
            Product = raw.Product,
            TermEndsAt = ParseTime(raw.TermEndsAt),
            CancelAtPeriodEnd = raw.CancelAtPeriodEnd,
            BillingPeriod = raw.BillingMonths is > 0 ? (raw.BillingMonths == 1 ? "Monthly" : raw.BillingMonths + " months") : null,
            FetchedAt = DateTime.UtcNow
        };

        var access = raw.Access;
        if (access != null)
        {
            snap.AccessEndsAt = ParseTime(access.EndsAt);
            snap.CancelAtPeriodEnd = access.CancelAtPeriodEnd || raw.CancelAtPeriodEnd;
            var m = access.Meters;
            if (m != null)
            {
                snap.FiveHour = ToInfo(m.FiveHour);
                snap.Week = ToInfo(m.Week);
                snap.Month = ToInfo(m.Month);
            }
        }
        return snap;
    }

    private static MeterInfo? ToInfo(RawMeter? m)
    {
        if (m == null) return null;
        if (!long.TryParse(m.LimitMicroCents, out var limit) || limit <= 0) return null;
        if (!long.TryParse(m.UsedMicroCents, out var used)) return null;
        return new MeterInfo
        {
            Used = used,
            Limit = limit,
            StartsAt = ParseTime(m.StartsAt),
            ResetsAt = ParseTime(m.ResetsAt)
        };
    }

    private static DateTime? ParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var dt))
            return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return null;
    }

    internal sealed class RawApiUsage
    {
        [JsonPropertyName("usage")] public RawApiWindows? Usage { get; set; }
    }

    internal sealed class RawApiWindows
    {
        [JsonPropertyName("rolling")] public RawApiWindow? Rolling { get; set; }
        [JsonPropertyName("weekly")] public RawApiWindow? Weekly { get; set; }
        [JsonPropertyName("monthly")] public RawApiWindow? Monthly { get; set; }
    }

    internal sealed class RawApiWindow
    {
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("percent")] public double Percent { get; set; }
        [JsonPropertyName("resetsAt")] public string? ResetsAt { get; set; }
    }

    /// <summary>
    /// Parse the public Go usage API response:
    /// { usage: { rolling: {status, percent, resetsAt}, weekly: {...}, monthly: {...} } }
    /// percent is 0..100. There is no dollar limit in this payload, so we
    /// synthesize a 0..10000 scale (1% = 100 units) to keep the same meter model.
    /// </summary>
    public static UsageSnapshot ParseApiKeyUsage(string json)
    {
        var raw = JsonSerializer.Deserialize<RawApiUsage>(json);
        var usage = raw?.Usage;
        if (usage == null) throw new JsonException("Missing usage object");

        const long scale = 10000;
        MeterInfo? ToInfo(RawApiWindow? w)
        {
            if (w == null) return null;
            var pct = Math.Clamp(w.Percent, 0, 100);
            return new MeterInfo
            {
                Used = (long)Math.Round(pct / 100.0 * scale),
                Limit = scale,
                ResetsAt = ParseTime(w.ResetsAt)
            };
        }

        var snap = new UsageSnapshot
        {
            Ok = true,
            Product = "go",
            FetchedAt = DateTime.UtcNow,
            FiveHour = ToInfo(usage.Rolling),
            Week = ToInfo(usage.Weekly),
            Month = ToInfo(usage.Monthly)
        };
        if (snap.FiveHour == null && snap.Week == null && snap.Month == null)
        {
            snap.Ok = false;
            snap.Error = "Usage response had no windows.";
        }
        return snap;
    }
}
