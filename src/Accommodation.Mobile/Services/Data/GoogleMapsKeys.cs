using System.Text.Json;
using Accommodation.Contracts.Settings;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// The Google Maps browser key for the field app. It is not built into the app (the APK is readable and the key may
/// change): the office enters it once under Settings › Google Maps in the web app and every client reads it from the
/// API (GET api/settings/maps). The last answer is kept in the JSON cache so a building's map still opens right after
/// an offline start, and it is re-read every 15 minutes while the app is open.
/// </summary>
public sealed class GoogleMapsKeys
{
    private readonly JsonCache _cache;
    private readonly AccommodationApiClient _api;
    private readonly IConnectivity _net;

    public GoogleMapsKeys(JsonCache cache, AccommodationApiClient api, IConnectivity net, ApiEnvironmentService env)
    {
        _cache = cache; _api = api; _net = net;
        env.Changed += Invalidate;      // another server has its own key (the caches are wiped by the switch)
    }

    private const string CacheKey = "google-maps-key";
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _key;
    private bool _cacheRead;
    private DateTime _refreshedUtc = DateTime.MinValue, _failedUtc = DateTime.MinValue;

    /// <summary>The key, or null when the office has not entered one (or nothing is known yet and the API is unreachable).</summary>
    public async Task<string?> GetKeyAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (!_cacheRead)
            {
                var cached = await _cache.GetAsync<GoogleMapsSettingsDto>(CacheKey);
                if (cached is not null) _key = Normalize(cached.Value.Value.ApiKey);
                _cacheRead = true;
            }
            var now = DateTime.UtcNow;
            if (_net.NetworkAccess == NetworkAccess.Internet && now - _refreshedUtc >= RefreshEvery && now - _failedUtc >= RetryAfterFailure)
                await RefreshAsync();
            return _key;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Forgets the last answer so the next call asks the API again (sign-out, server change).</summary>
    public void Invalidate()
    {
        _refreshedUtc = DateTime.MinValue;
        _failedUtc = DateTime.MinValue;
        _cacheRead = false;
        _key = null;
    }

    private async Task RefreshAsync()
    {
        try
        {
            var dto = await _api.GetGoogleMapsSettingsAsync() ?? new GoogleMapsSettingsDto(null);
            _key = Normalize(dto.ApiKey);
            _refreshedUtc = DateTime.UtcNow;
            await _cache.PutAsync(CacheKey, dto);
        }
        // a failed refresh keeps whatever key is in memory (the cached one, if any) and waits a minute before retrying
        catch (HttpRequestException) { _failedUtc = DateTime.UtcNow; }
        catch (TaskCanceledException) { _failedUtc = DateTime.UtcNow; }
        catch (JsonException) { _failedUtc = DateTime.UtcNow; }
    }

    private static string? Normalize(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
}
