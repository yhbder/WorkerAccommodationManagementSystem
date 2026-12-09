using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// Live-first reads of preventive visits with a silent SQLite fallback: every successful response is
/// written to the CachedJson table under its route, and read back only when the call fails or the device
/// is offline. Returns where the data came from so the page can show "saved data from …".
/// </summary>
public sealed class PreventiveStore(JsonCache cache, AccommodationApiClient api, IConnectivity net)
{
    private const string ListPrefix = "preventive:list:";
    private bool Online => net.NetworkAccess == NetworkAccess.Internet;

    public async Task<(PagedResult<PreventiveOccurrenceListItemDto> Page, LoadInfo Info)> GetOccurrencesAsync(PreventiveOccurrenceFilter filter, CancellationToken ct = default)
    {
        var key = ListPrefix + filter.ToQuery();
        if (Online)
        {
            try
            {
                var page = await api.GetPreventiveOccurrencesAsync(filter, ct);
                await cache.PutAsync(key, page);
                return (page, new LoadInfo(false, DateTime.UtcNow));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        var cached = await cache.GetAsync<PagedResult<PreventiveOccurrenceListItemDto>>(key);
        return cached is null
            ? (new PagedResult<PreventiveOccurrenceListItemDto>([], 0, filter.Skip, filter.Take), LoadInfo.Nothing)
            : (cached.Value.Value, new LoadInfo(true, cached.Value.AtUtc));
    }

    public async Task<(PreventiveOccurrenceDto? Item, LoadInfo Info)> GetOccurrenceAsync(Guid id, CancellationToken ct = default)
    {
        var key = DetailKey(id);
        if (Online)
        {
            try
            {
                var item = await api.GetPreventiveOccurrenceAsync(id, ct);
                if (item is not null) await cache.PutAsync(key, item);
                return (item, new LoadInfo(false, DateTime.UtcNow));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        var cached = await cache.GetAsync<PreventiveOccurrenceDto>(key);
        return cached is null ? (null, LoadInfo.Nothing) : (cached.Value.Value, new LoadInfo(true, cached.Value.AtUtc));
    }

    /// <summary>
    /// Keeps the cached detail and every cached list row in step with an optimistic local change (a ticked checklist,
    /// a completion queued offline), so the list does not keep showing the visit as Scheduled (dry-run defect D-023).
    /// </summary>
    public async Task RememberAsync(PreventiveOccurrenceDto item)
    {
        await cache.PutAsync(DetailKey(item.Id), item);
        await cache.UpdateAllAsync<PagedResult<PreventiveOccurrenceListItemDto>>(ListPrefix, page =>
        {
            if (page.Items.All(v => v.Id != item.Id)) return null;
            var done = item.Checklist.Count(c => c.Done);
            var items = page.Items.Select(v => v.Id == item.Id ? v with { Status = item.Status, ChecklistDone = done, ChecklistTotal = item.Checklist.Count } : v).ToList();
            return page with { Items = items };
        });
    }

    private static string DetailKey(Guid id) => $"preventive:occurrence:{id}";
}
