using System.Text.Json;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// Live-first reads of preventive visits with a silent SQLite fallback: every successful response is
/// written to the CachedJson table under its route, and read back only when the call fails or the device
/// is offline. Returns where the data came from so the page can show "saved data from …".
/// </summary>
public sealed class PreventiveStore(LocalDb db, AccommodationApiClient api, IConnectivity net)
{
    private bool Online => net.NetworkAccess == NetworkAccess.Internet;

    public async Task<(PagedResult<PreventiveOccurrenceListItemDto> Page, LoadInfo Info)> GetOccurrencesAsync(PreventiveOccurrenceFilter filter, CancellationToken ct = default)
    {
        var key = $"preventive:list:{filter.ToQuery()}";
        if (Online)
        {
            try
            {
                var page = await api.GetPreventiveOccurrencesAsync(filter, ct);
                await PutAsync(key, page);
                return (page, new LoadInfo(false, DateTime.UtcNow));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        var cached = await GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>(key);
        return cached is null
            ? (new PagedResult<PreventiveOccurrenceListItemDto>([], 0, filter.Skip, filter.Take), LoadInfo.Nothing)
            : (cached.Value.Value, new LoadInfo(true, cached.Value.AtUtc));
    }

    public async Task<(PreventiveOccurrenceDto? Item, LoadInfo Info)> GetOccurrenceAsync(Guid id, CancellationToken ct = default)
    {
        var key = $"preventive:occurrence:{id}";
        if (Online)
        {
            try
            {
                var item = await api.GetPreventiveOccurrenceAsync(id, ct);
                if (item is not null) await PutAsync(key, item);
                return (item, new LoadInfo(false, DateTime.UtcNow));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        var cached = await GetAsync<PreventiveOccurrenceDto>(key);
        return cached is null ? (null, LoadInfo.Nothing) : (cached.Value.Value, new LoadInfo(true, cached.Value.AtUtc));
    }

    /// <summary>Keeps the cached detail in step with an optimistic local change (e.g. ticked checklist while offline).</summary>
    public Task RememberAsync(PreventiveOccurrenceDto item) => PutAsync($"preventive:occurrence:{item.Id}", item);

    private async Task PutAsync<T>(string key, T value)
    {
        var c = await db.TryGetAsync();
        if (c is null) return;
        await c.InsertOrReplaceAsync(new CachedJson { Key = key, Json = JsonSerializer.Serialize(value, ApiJson.Options), AtUtc = DateTime.UtcNow });
    }

    private async Task<(T Value, DateTime AtUtc)?> GetAsync<T>(string key)
    {
        var c = await db.TryGetAsync();
        if (c is null) return null;
        var row = await c.FindAsync<CachedJson>(key);
        if (row is null) return null;
        try
        {
            var value = JsonSerializer.Deserialize<T>(row.Json, ApiJson.Options);
            return value is null ? null : (value, row.AtUtc);
        }
        catch (JsonException) { return null; }
    }
}
