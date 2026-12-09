using System.Globalization;
using System.Text.Json;
using Accommodation.Contracts.Setup;
using Accommodation.Mobile.Resources.Strings;
using Accommodation.Mobile.Services.Api;
using Microsoft.Extensions.Localization;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// The office-managed reference lists (room types, worker and maintenance categories, ...) for the device. Codes are
/// no longer a closed enum: the office can add one (e.g. a "PestControl" category) the app has never been built with,
/// so names come from the server's list, kept in memory for synchronous lookups while rendering and persisted in the
/// JSON cache so a technician offline still sees names instead of codes. The resx keys stay as the fallback for
/// built-in codes before the first successful load.
/// </summary>
public sealed class LookupStore(JsonCache cache, AccommodationApiClient api, IConnectivity net, IStringLocalizer<SharedResource> L)
{
    private const string CacheKey = "lookups";
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Snapshot _snapshot = Snapshot.Empty;
    private bool _cacheRead;
    private DateTime _refreshedUtc = DateTime.MinValue, _failedUtc = DateTime.MinValue;
    private Task? _refreshing;

    private bool Online => net.NetworkAccess == NetworkAccess.Internet;

    /// <summary>
    /// Reads the cached copy once, then refreshes from the API when online: awaited when nothing is known yet (first
    /// start, or a sign-in after an earlier failed call), otherwise in the background so a page never waits for it.
    /// </summary>
    public async Task EnsureLoadedAsync()
    {
        if (!_cacheRead)
        {
            await _gate.WaitAsync();
            try
            {
                if (!_cacheRead)
                {
                    var cached = await cache.GetAsync<List<LookupItemDto>>(CacheKey);
                    if (cached is not null) _snapshot = new Snapshot(cached.Value.Value);
                    _cacheRead = true;
                }
            }
            finally { _gate.Release(); }
        }

        var now = DateTime.UtcNow;
        if (!Online || now - _refreshedUtc < RefreshEvery || now - _failedUtc < RetryAfterFailure) return;
        var refresh = _refreshing is { IsCompleted: false } running ? running : _refreshing = RefreshAsync();
        if (_snapshot.Items.Count == 0) await refresh;
    }

    /// <summary>Active (or all) items of one list in the office's order.</summary>
    public async Task<IReadOnlyList<LookupItemDto>> ItemsAsync(LookupKind kind, bool activeOnly = true)
    {
        await EnsureLoadedAsync();
        return _snapshot.Items
            .Where(i => i.Kind == kind && (!activeOnly || i.IsActive))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The item when the store knows the code (retired items included), so a caller can keep it selectable.</summary>
    public LookupItemDto? Find(LookupKind kind, string? code) =>
        string.IsNullOrEmpty(code) ? null : _snapshot.ByCode.GetValueOrDefault((kind, code));

    /// <summary>
    /// Display name in the UI language: the Arabic name under an Arabic culture when the office entered one, else the
    /// name; a code the store does not know falls back to the app's own resource for built-in codes, then to the code.
    /// Uses CurrentUICulture like the localizer does, so a list and its resx fallback never disagree on language.
    /// </summary>
    public string Name(LookupKind kind, string? code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        if (Find(kind, code) is { } item)
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(item.NameAr)
                ? item.NameAr!
                : item.Name;
        var res = L[$"{kind}.{code}"];
        return res.ResourceNotFound ? code : res.Value;
    }

    private async Task RefreshAsync()
    {
        try
        {
            var items = await api.GetLookupsAsync();
            _snapshot = new Snapshot(items);
            _refreshedUtc = DateTime.UtcNow;
            await cache.PutAsync(CacheKey, items);
        }
        // a failed refresh keeps whatever copy is in memory (the cached one, if any) and waits a minute before retrying
        catch (HttpRequestException) { _failedUtc = DateTime.UtcNow; }
        catch (TaskCanceledException) { _failedUtc = DateTime.UtcNow; }
        catch (JsonException) { _failedUtc = DateTime.UtcNow; }
    }

    /// <summary>Immutable so a background refresh swaps it in one assignment while a page is rendering.</summary>
    private sealed class Snapshot
    {
        public static readonly Snapshot Empty = new([]);

        public Snapshot(IReadOnlyList<LookupItemDto> items)
        {
            Items = items;
            ByCode = new Dictionary<(LookupKind, string), LookupItemDto>(KeyComparer.Instance);
            foreach (var i in items) ByCode.TryAdd((i.Kind, i.Code), i);
        }

        public IReadOnlyList<LookupItemDto> Items { get; }
        public Dictionary<(LookupKind, string), LookupItemDto> ByCode { get; }
    }

    /// <summary>Codes compare case-insensitively, so a code imported in another case still finds its name.</summary>
    private sealed class KeyComparer : IEqualityComparer<(LookupKind Kind, string Code)>
    {
        public static readonly KeyComparer Instance = new();
        public bool Equals((LookupKind Kind, string Code) x, (LookupKind Kind, string Code) y) =>
            x.Kind == y.Kind && StringComparer.OrdinalIgnoreCase.Equals(x.Code, y.Code);
        public int GetHashCode((LookupKind Kind, string Code) k) =>
            HashCode.Combine(k.Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(k.Code));
    }
}
