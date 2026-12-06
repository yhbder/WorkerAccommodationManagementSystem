using Microsoft.Extensions.Localization;

namespace Accommodation.Mobile.Helpers;

public static class TimeText
{
    /// <summary>"just now", "5 min ago", "3 h ago", "2 d ago" from a UTC instant.</summary>
    public static string Ago(DateTime utc, IStringLocalizer l)
    {
        var span = DateTime.UtcNow - utc;
        if (span < TimeSpan.FromMinutes(1)) return l["Ago.JustNow"];
        if (span < TimeSpan.FromHours(1)) return l["Ago.Minutes", (int)span.TotalMinutes];
        if (span < TimeSpan.FromDays(1)) return l["Ago.Hours", (int)span.TotalHours];
        return l["Ago.Days", (int)span.TotalDays];
    }

    public static string Ago(DateTimeOffset at, IStringLocalizer l) => Ago(at.UtcDateTime, l);
}
