namespace Accommodation.Contracts.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Skip, int Take);

public sealed record AttachmentDto(Guid Id, string Url, string ContentType, long SizeBytes, DateTimeOffset UploadedAt);

/// <summary>Photo bytes travel as base64 in a JSON body; the API stores them and returns a public URL.</summary>
public sealed record UploadPhotoRequest(string EntityType, Guid? EntityId, string Base64Content, string ContentType, string? FileName);

/// <summary>
/// A code and its bilingual name as the pickers list them. <paramref name="Name"/> is the English name, <paramref name="NameAr"/>
/// the Arabic one (null when the office has not entered it); <see cref="DisplayName"/> is the one for the current UI language.
/// </summary>
public sealed record LookupDto(Guid Id, string Code, string Name, string? NameAr = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

/// <summary>
/// Every named thing in the system (site, building, floor, employer, worker, user, role, asset, access group, Setup list
/// item, employer contact) carries an English name and an Arabic name. The English name is required and is what the
/// data and the API identify records by; the Arabic name is optional. Screens show the name of the current UI language and
/// fall back to the other one when it is empty, through <see cref="Display"/>.
/// </summary>
public static class Bilingual
{
    /// <summary>True when the current UI culture is Arabic.</summary>
    public static bool IsArabic => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    /// <summary>The Arabic name under an Arabic UI when it is not empty, else the English name (never null).</summary>
    public static string Display(string? english, string? arabic) => Display(english, arabic, IsArabic);

    /// <summary>The name for an explicit language choice, each side falling back to the other when empty.</summary>
    public static string Display(string? english, string? arabic, bool arabicUi)
    {
        var en = string.IsNullOrWhiteSpace(english) ? null : english;
        var ar = string.IsNullOrWhiteSpace(arabic) ? null : arabic;
        return (arabicUi ? ar ?? en : en ?? ar) ?? "";
    }

    /// <summary>Trims an optional Arabic name and turns blanks into null, as every save endpoint stores it.</summary>
    public static string? Clean(string? arabic) => string.IsNullOrWhiteSpace(arabic) ? null : arabic.Trim();
}
