namespace Accommodation.Contracts.Setup;

/// <summary>One translation as the apps consume it: the English text and the Arabic text (null when not translated).</summary>
public sealed record LocalizationEntryDto(string Key, string En, string? Ar);

/// <summary>
/// Every user-facing text of the apps. <see cref="Version"/> changes whenever a text is edited and doubles as the
/// ETag of <c>GET api/localization</c>, so a client polls cheaply and gets 304 while nothing changed.
/// </summary>
public sealed record LocalizationBundleDto(string Version, IReadOnlyList<LocalizationEntryDto> Items);

/// <summary>One text as the Setup › Localization screen manages it, with the values the application shipped with.</summary>
public sealed record LocalizationResourceDto(
    string Key,
    string English,
    string? Arabic,
    string DefaultEnglish,
    string? DefaultArabic,
    bool IsCustomized,
    DateTime? ModifiedOnUtc);

public sealed record SaveLocalizationRequest(string English, string? Arabic);
