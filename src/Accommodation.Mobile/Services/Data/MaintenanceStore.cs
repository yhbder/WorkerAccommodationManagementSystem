using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// Live-first reads of maintenance requests with a silent SQLite fallback, so a technician whose API is unreachable
/// still sees the work assigned to them (dry-run defect D-022) and a request changed offline keeps its new status
/// on the screen until the queue is flushed (D-023).
/// </summary>
public sealed class MaintenanceStore(JsonCache cache, AccommodationApiClient api, IConnectivity net)
{
    private const string ListPrefix = "maintenance:list:";
    private bool Online => net.NetworkAccess == NetworkAccess.Internet;

    public async Task<(PagedResult<MaintenanceListItemDto> Page, LoadInfo Info)> GetRequestsAsync(MaintenanceFilter filter, CancellationToken ct = default)
    {
        var key = ListPrefix + filter.ToQuery();
        if (Online)
        {
            try
            {
                var page = await api.GetMaintenanceAsync(filter, ct);
                await cache.PutAsync(key, page);
                return (page, new LoadInfo(false, DateTime.UtcNow));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        var cached = await cache.GetAsync<PagedResult<MaintenanceListItemDto>>(key);
        return cached is null
            ? (new PagedResult<MaintenanceListItemDto>([], 0, filter.Skip, filter.Take), LoadInfo.Nothing)
            : (cached.Value.Value, new LoadInfo(true, cached.Value.AtUtc));
    }

    public async Task<(MaintenanceRequestDto? Item, LoadInfo Info)> GetRequestAsync(Guid id, CancellationToken ct = default)
    {
        var key = DetailKey(id);
        if (Online)
        {
            try
            {
                var item = await api.GetMaintenanceAsync(id, ct);
                if (item is not null) await cache.PutAsync(key, item);
                return (item, new LoadInfo(false, DateTime.UtcNow));
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }
        var cached = await cache.GetAsync<MaintenanceRequestDto>(key);
        return cached is null ? (null, LoadInfo.Nothing) : (cached.Value.Value, new LoadInfo(true, cached.Value.AtUtc));
    }

    /// <summary>Keeps the cached detail and every cached list row in step with a change made on the device.</summary>
    public async Task RememberAsync(MaintenanceRequestDto item)
    {
        await cache.PutAsync(DetailKey(item.Id), item);
        await cache.UpdateAllAsync<PagedResult<MaintenanceListItemDto>>(ListPrefix, page =>
        {
            if (page.Items.All(r => r.Id != item.Id)) return null;
            var items = page.Items.Select(r => r.Id == item.Id ? r with { Status = item.Status, TechnicianName = item.TechnicianName, IsOverdue = item.IsOverdue } : r).ToList();
            return page with { Items = items };
        });
    }

    private static string DetailKey(Guid id) => $"maintenance:request:{id}";
}
