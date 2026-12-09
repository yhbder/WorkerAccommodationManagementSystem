using System.Globalization;
using Accommodation.Contracts.Setup;
using Accommodation.Web.Services.Api;

namespace Accommodation.Web.Services.Ui;

/// <summary>
/// The Setup reference lists for one circuit: fills dropdowns and turns stored codes into the names the office
/// gave them (Arabic when the UI is Arabic). Loaded once per circuit on first use and reloaded after a Setup
/// screen saves. Until it is loaded, or for a code the lists do not know, <see cref="Name"/> returns the code
/// itself, so a page never shows an empty label.
/// </summary>
public sealed class LookupCatalog(AccommodationApiClient api)
{
    private List<LookupItemDto> _items = [];
    private Task? _loading;

    public bool IsLoaded { get; private set; }

    public event Action? Changed;

    public Task EnsureLoadedAsync() => IsLoaded ? Task.CompletedTask : _loading ??= LoadAsync();

    public async Task RefreshAsync()
    {
        IsLoaded = false;
        _loading = null;
        await EnsureLoadedAsync();
        Changed?.Invoke();
    }

    private async Task LoadAsync()
    {
        _items = await api.GetLookupsAsync();
        IsLoaded = true;
    }

    /// <summary>Items of one kind, active ones unless asked otherwise, plus <paramref name="keep"/> (the value a row already has) even when retired.</summary>
    public IReadOnlyList<LookupItemDto> Items(LookupKind kind, bool activeOnly = true, string? keep = null, string? parentCode = null) =>
        _items.Where(x => x.Kind == kind
                          && (!activeOnly || x.IsActive || (keep is not null && string.Equals(x.Code, keep, StringComparison.OrdinalIgnoreCase)))
                          && (parentCode is null || string.Equals(x.ParentCode, parentCode, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToList();

    public LookupItemDto? Find(LookupKind kind, string? code) =>
        code is null ? null : _items.FirstOrDefault(x => x.Kind == kind && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>Display name of a code in the current UI language; the code itself when unknown.</summary>
    public string Name(LookupKind kind, string? code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        var item = Find(kind, code);
        if (item is null) return code;
        return IsArabic && !string.IsNullOrWhiteSpace(item.NameAr) ? item.NameAr : item.Name;
    }

    public static string NameOf(LookupItemDto item) =>
        IsArabic && !string.IsNullOrWhiteSpace(item.NameAr) ? item.NameAr : item.Name;

    private static bool IsArabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
}
