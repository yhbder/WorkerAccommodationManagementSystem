using System.Globalization;
using Accommodation.Api.Auth;
using Accommodation.Contracts.Common;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Picks the name to send for the request's language. Every named entity stores an English name (required) and an
/// Arabic name (optional); the primary DTOs carry both, but the related-name fields of other DTOs (EmployerName on a
/// worker, BuildingName on a request, TechnicianName…) and the report columns carry one value, resolved here from the
/// request culture that <c>UseRequestLocalization</c> read from Accept-Language (UI culture only; the thread culture
/// stays English so number and date handling is unchanged). Inside an EF projection write the conditional out with
/// <see cref="Arabic"/> captured first, as the helpers are not translatable.
/// </summary>
public static class Names
{
    /// <summary>True when the current request asked for Arabic.</summary>
    public static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    /// <summary>The name for the current request culture: Arabic when asked for and entered, else English, each falling back to the other.</summary>
    public static string Of(string? english, string? arabic) => Bilingual.Display(english, arabic, Arabic);

    /// <summary>The name for an explicit language choice (a report's lang parameter, a scheduled run).</summary>
    public static string Of(string? english, string? arabic, bool arabicUi) => Bilingual.Display(english, arabic, arabicUi);

    /// <summary>Null-propagating form for optional relations (<c>Names.OrNull(r.Technician?.FullName, r.Technician?.FullNameAr)</c>).</summary>
    public static string? OrNull(string? english, string? arabic) => english is null && arabic is null ? null : Of(english, arabic);

    /// <summary>Trims an optional Arabic name; blanks become null. Throws the field's validation problem past <paramref name="maxLength"/>.</summary>
    public static string? Clean(string? arabic, string field, int maxLength = 200)
    {
        var value = Bilingual.Clean(arabic);
        if (value is { Length: var n } && n > maxLength) throw ApiProblemException.Validation(field, $"Arabic name must be at most {maxLength} characters.");
        return value;
    }
}
