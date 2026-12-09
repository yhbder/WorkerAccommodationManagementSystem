using Accommodation.Contracts.Maintenance;
using Microsoft.Extensions.Localization;

namespace Accommodation.Mobile.Helpers;

/// <summary>
/// Texts the API generates in English and the app shows in the user's language (dry-run defects D-017 and D-024).
/// A maintenance timeline entry carries a message code and arguments next to its English sentence; the code maps to
/// the resource E.{Code}, an argument of the form "@Enum.Member" to that enum's own resource. A role name from the
/// token maps to Role.{NameWithoutSpaces}. Anything the resources do not know falls back to the English text.
/// </summary>
public static class ServerText
{
    public static string EventText(this IStringLocalizer L, MaintenanceEventDto e)
    {
        if (e.Code is null) return e.Text;
        var s = L[$"E.{e.Code}"];
        if (s.ResourceNotFound) return e.Text;
        var values = (e.Args ?? []).Select(x => (object)(x.Length > 1 && x[0] == '@' ? Label(L, x[1..]) : x)).ToArray();
        try { return string.Format(s.Value, values); }
        catch (FormatException) { return e.Text; }
    }

    public static string RoleName(this IStringLocalizer L, string role)
    {
        var s = L[$"Role.{role.Replace(" ", "")}"];
        return s.ResourceNotFound ? role : s.Value;
    }

    private static string Label(IStringLocalizer L, string key)
    {
        var s = L[key];
        if (s.ResourceNotFound && key.StartsWith("DiscrepancyKind.")) s = L["Discrepancy." + key["DiscrepancyKind.".Length..]];   // the app names that enum's resources differently
        return s.ResourceNotFound ? key[(key.IndexOf('.') + 1)..] : s.Value;
    }
}
