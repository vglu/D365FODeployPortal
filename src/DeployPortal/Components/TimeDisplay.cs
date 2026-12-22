using System.Globalization;

namespace DeployPortal.Components;

/// <summary>
/// One place for how timestamps are shown across every page. Stored times are UTC
/// (QueuedAt/StartedAt/CompletedAt = DateTime.UtcNow), and this is a server-rendered app, so
/// "local time" would be the server's zone and mean different things to different users. To stay
/// unambiguous we render UTC explicitly, with a relative phrase available for tooltips.
/// </summary>
public static class TimeDisplay
{
    private const string Dash = "—";

    private static DateTime AsUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime();

    /// <summary>Date + minute, e.g. "2026-12-18 14:05 UTC". Dash when null.</summary>
    public static string Utc(DateTime? dt) =>
        dt is null ? Dash : AsUtc(dt.Value).ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>Date + seconds, e.g. "2026-12-18 14:05:32 UTC". Dash when null.</summary>
    public static string UtcSeconds(DateTime? dt) =>
        dt is null ? Dash : AsUtc(dt.Value).ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

    /// <summary>Relative phrase for tooltips, e.g. "5 min ago", "2 h ago", "just now".</summary>
    public static string Relative(DateTime? dt)
    {
        if (dt is null) return Dash;
        var delta = DateTime.UtcNow - AsUtc(dt.Value);
        if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
        if (delta.TotalSeconds < 45) return "just now";
        if (delta.TotalMinutes < 60) return $"{(int)delta.TotalMinutes} min ago";
        if (delta.TotalHours < 24) return $"{(int)delta.TotalHours} h ago";
        return $"{(int)delta.TotalDays} d ago";
    }

    /// <summary>A completed duration as a compact string, e.g. "1m 42s", "3h 05m". Dash when either end is null.</summary>
    public static string Duration(DateTime? start, DateTime? end)
    {
        if (start is null || end is null) return Dash;
        var d = AsUtc(end.Value) - AsUtc(start.Value);
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        if (d.TotalHours >= 1) return $"{(int)d.TotalHours}h {d.Minutes:D2}m";
        if (d.TotalMinutes >= 1) return $"{(int)d.TotalMinutes}m {d.Seconds:D2}s";
        return $"{d.Seconds}s";
    }
}
