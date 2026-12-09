using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts.Setup;
using Accommodation.Web.Services.Api;
using Accommodation.Web.Services.Auth;

namespace Accommodation.Web.Services.Ui;

/// <summary>
/// The editable texts (Setup › Localization) for the whole process: one copy shared by every circuit, loaded from
/// <c>GET api/localization</c> at start-up, re-checked every minute with the bundle's ETag (a 304 costs nothing)
/// and reloaded at once after the Localization screen saves. <see cref="DbStringLocalizer{T}"/> reads it on every
/// label; a key the store does not hold (the API was down at start-up, or a brand-new key) falls back to the resx.
/// </summary>
public sealed class LocalizationStore(IHttpClientFactory http, ILogger<LocalizationStore> log)
{
    public static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(1);

    private FrozenDictionary<string, LocalizationEntryDto> _items = FrozenDictionary<string, LocalizationEntryDto>.Empty;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The process-wide instance, for the static DataAnnotations messages (<c>ValidationText</c>).</summary>
    public static LocalizationStore? Current { get; private set; }

    public string? Version { get; private set; }
    public DateTime? LoadedAtUtc { get; private set; }
    public bool IsLoaded => Version is not null;
    public int Count => _items.Count;

    /// <summary>Raised after the texts changed; circuits re-render their labels on the next render anyway.</summary>
    public event Action? Changed;

    public bool TryGet(string key, out LocalizationEntryDto entry) => _items.TryGetValue(key, out entry!);

    /// <summary>The text of <paramref name="key"/> in the current UI culture (Arabic falls back to English), or null when unknown.</summary>
    public string? Text(string key)
    {
        if (!_items.TryGetValue(key, out var e)) return null;
        var ar = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        return ar && !string.IsNullOrEmpty(e.Ar) ? e.Ar : e.En;
    }

    /// <summary>First load; a failure (API down) is logged and leaves the resx texts in charge until the next poll.</summary>
    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        Current ??= this;
        if (IsLoaded) return;
        await RefreshAsync(ct);
    }

    /// <summary>Fetches the bundle when its version differs from the one held; returns true when the texts changed.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/localization");
            if (Version is not null) request.Headers.TryAddWithoutValidation("If-None-Match", $"\"{Version}\"");
            using var resp = await http.CreateClient(TokenRefresher.PlainClientName).SendAsync(request, ct);
            if (resp.StatusCode == HttpStatusCode.NotModified) return false;
            if (!resp.IsSuccessStatusCode)
            {
                log.LogWarning("Localization bundle: HTTP {Status}; keeping {Count} cached text(s)", (int)resp.StatusCode, _items.Count);
                return false;
            }
            var bundle = await resp.Content.ReadFromJsonAsync<LocalizationBundleDto>(ApiJson.Options, ct);
            if (bundle is null) return false;
            _items = bundle.Items.ToFrozenDictionary(x => x.Key, StringComparer.Ordinal);
            Version = bundle.Version;
            LoadedAtUtc = DateTime.UtcNow;
            log.LogInformation("Localization bundle {Version} loaded: {Count} text(s)", bundle.Version, _items.Count);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Localization bundle unavailable; keeping {Count} cached text(s)", _items.Count);
            return false;
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
        return true;
    }
}

/// <summary>Polls the bundle's ETag once a minute so an edit made on another server reaches this one too.</summary>
public sealed class LocalizationRefresher(LocalizationStore store) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(LocalizationStore.PollEvery);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await store.RefreshAsync(stoppingToken);
    }
}
