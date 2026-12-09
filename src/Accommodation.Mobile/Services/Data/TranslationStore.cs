using System.Text.Json;
using Accommodation.Contracts.Setup;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// The texts the office edits under Setup › Localization, for the device: loaded from <c>GET api/localization</c>
/// (anonymous, so the sign-in screen is covered too), kept in memory for the synchronous lookups the localizer
/// makes while rendering, and persisted in the JSON cache so an offline start still shows the office's wording.
/// Re-checked with the bundle's ETag every minute while the app is open (and when the device comes back online);
/// the embedded resx stays the fallback for any key the bundle does not hold.
/// </summary>
public sealed class TranslationStore(JsonCache cache, AccommodationApiClient api, IConnectivity net)
{
    private const string CacheKey = "translations";
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);       // a timer tick lands just short of the interval

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Dictionary<string, LocalizationEntryDto> _items = new(StringComparer.Ordinal);
    private string? _version;
    private bool _cacheRead;
    private DateTime _refreshedUtc = DateTime.MinValue, _failedUtc = DateTime.MinValue;
    private Task? _refreshing, _loop;

    private bool Online => net.NetworkAccess == NetworkAccess.Internet;

    public int Count => _items.Count;

    /// <summary>Raised after a newer bundle replaced the texts; the shell re-renders so labels follow.</summary>
    public event Action? Changed;

    public bool TryGet(string key, out LocalizationEntryDto entry) => _items.TryGetValue(key, out entry!);

    /// <summary>Reads the cached copy once, then refreshes when online and due; never blocks a page on the network.</summary>
    public async Task EnsureLoadedAsync()
    {
        if (!_cacheRead)
        {
            await _gate.WaitAsync();
            try
            {
                if (!_cacheRead)
                {
                    var cached = await cache.GetAsync<LocalizationBundleDto>(CacheKey);
                    if (cached is not null) Swap(cached.Value.Value);
                    _cacheRead = true;
                    _loop = PollAsync();
                    net.ConnectivityChanged += (_, e) => { if (e.NetworkAccess == NetworkAccess.Internet) _ = EnsureLoadedAsync(); };
                }
            }
            finally { _gate.Release(); }
        }
        var now = DateTime.UtcNow;
        if (!Online || now - _refreshedUtc < RefreshEvery - Slack || now - _failedUtc < RetryAfterFailure) return;
        if (_refreshing is not { IsCompleted: false }) _refreshing = RefreshAsync();
        if (_items.Count == 0) await _refreshing;        // first start: wait so the first screen is already in the office's wording
    }

    /// <summary>Keeps the texts current while the app is open: one conditional request per minute, answered 304 when nothing changed.</summary>
    private async Task PollAsync()
    {
        using var timer = new PeriodicTimer(RefreshEvery);
        while (await timer.WaitForNextTickAsync()) await EnsureLoadedAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            var bundle = await api.GetLocalizationAsync(_version);
            _refreshedUtc = DateTime.UtcNow;
            if (bundle is null) return;                      // 304: what we hold is current
            Swap(bundle);
            await cache.PutAsync(CacheKey, bundle);
            Changed?.Invoke();
        }
        catch (HttpRequestException) { _failedUtc = DateTime.UtcNow; }
        catch (TaskCanceledException) { _failedUtc = DateTime.UtcNow; }
        catch (JsonException) { _failedUtc = DateTime.UtcNow; }
    }

    private void Swap(LocalizationBundleDto bundle)
    {
        var items = new Dictionary<string, LocalizationEntryDto>(StringComparer.Ordinal);
        foreach (var e in bundle.Items) items[e.Key] = e;
        _items = items;
        _version = bundle.Version;
    }
}
