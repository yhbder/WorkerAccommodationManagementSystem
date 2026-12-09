using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Notifications;
using Microsoft.Extensions.Localization;

namespace Accommodation.Web.Helpers;

/// <summary>
/// Renders server-generated texts (notifications, maintenance timeline) in the current culture. The API stores each
/// text as an English sentence plus a message code and arguments; the code maps to a resource (N.{Code}.Title,
/// N.{Code}.Body, E.{Code}), arguments of the form "@Enum.Member" are localised through the enum's own resource, and
/// a ".One" variant of the resource is used when the first argument is "1". Anything the resources do not know falls
/// back to the English text, so an old row or a new code never shows an empty line.
/// </summary>
public static class ServerText
{
    public static string NotificationTitle(this IStringLocalizer L, NotificationDto n) => Render(L, n.Code is null ? null : $"N.{n.Code}.Title", n.Args, n.Title);
    public static string NotificationBody(this IStringLocalizer L, NotificationDto n) => Render(L, n.Code is null ? null : $"N.{n.Code}.Body", n.Args, n.Body);
    public static string EventText(this IStringLocalizer L, MaintenanceEventDto e) => Render(L, e.Code is null ? null : $"E.{e.Code}", e.Args, e.Text);

    public static string Render(IStringLocalizer L, string? key, IReadOnlyList<string>? args, string fallback)
    {
        if (key is null) return fallback;
        var a = args ?? [];
        var s = a.Count > 0 && a[0] == "1" ? L[key + ".One"] : L[key];
        if (s.ResourceNotFound) s = L[key];
        if (s.ResourceNotFound) return fallback;
        var values = a.Select(x => (object)(x.Length > 1 && x[0] == '@' ? Label(L, x[1..]) : x)).ToArray();
        try { return string.Format(s.Value, values); }
        catch (FormatException) { return fallback; }
    }

    private static string Label(IStringLocalizer L, string key)
    {
        var s = L[key];
        return s.ResourceNotFound ? key[(key.IndexOf('.') + 1)..] : s.Value;
    }
}
