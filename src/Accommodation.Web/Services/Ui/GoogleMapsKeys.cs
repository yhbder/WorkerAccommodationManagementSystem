using Accommodation.Web.Services.Api;
using Microsoft.Extensions.Options;

namespace Accommodation.Web.Services.Ui;

/// <summary>
/// Resolves the Google Maps browser key for the address card: the key an administrator stored under Settings wins,
/// otherwise the server configuration (<see cref="GoogleMapsOptions.ApiKey"/>), otherwise none. Scoped per circuit and
/// cached for a minute so every address card does not call the API again.
/// </summary>
public sealed class GoogleMapsKeys(AccommodationApiClient api, IOptions<GoogleMapsOptions> options, TimeProvider clock)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private string? _key;
    private DateTimeOffset _fetchedAt = DateTimeOffset.MinValue;

    public GoogleMapsOptions Options => options.Value;

    /// <summary>The key to load the Maps JavaScript API with, or null when none is configured anywhere.</summary>
    public async Task<string?> GetKeyAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        if (now - _fetchedAt < CacheFor) return _key;
        string? stored = null;
        try
        {
            var r = await api.GetGoogleMapsSettingsAsync(ct);
            if (r.Ok) stored = r.Value?.ApiKey;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        _key = !string.IsNullOrWhiteSpace(stored) ? stored : (options.Value.IsConfigured ? options.Value.ApiKey : null);
        _fetchedAt = now;
        return _key;
    }

    /// <summary>Forget the cached key (after the Settings page saved a new one).</summary>
    public void Invalidate() => _fetchedAt = DateTimeOffset.MinValue;
}
