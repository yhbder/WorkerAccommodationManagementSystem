using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Dashboard;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;

namespace Accommodation.Mobile.Services.Api;

/// <summary>
/// Typed client over the shared Web API. The AuthHeaderHandler adds the bearer token and
/// refreshes it; this class only knows routes and DTOs (shared through Accommodation.Contracts).
/// Writes carry a client-generated operation id as Idempotency-Key so retries are safe.
/// </summary>
public sealed class AccommodationApiClient(HttpClient http)
{
    public Uri BaseAddress => http.BaseAddress!;

    // ---- Me / dashboard --------------------------------------------------------
    public Task<UserProfileDto?> GetMeAsync(CancellationToken ct = default) =>
        http.GetFromJsonAsync<UserProfileDto>("api/me", ApiJson.Options, ct);

    public Task<DashboardSummaryDto?> GetDashboardAsync(string? buildingCode = null, CancellationToken ct = default) =>
        http.GetFromJsonAsync<DashboardSummaryDto>(
            $"api/dashboard/summary{(buildingCode is null ? "" : $"?buildingCode={Uri.EscapeDataString(buildingCode)}")}",
            ApiJson.Options, ct);

    // ---- Inventory --------------------------------------------------------------
    public async Task<List<BuildingDto>> GetMyBuildingsAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<BuildingDto>>("api/buildings/mine", ApiJson.Options, ct) ?? [];

    public Task<BuildingSnapshotDto?> GetBuildingSnapshotAsync(Guid buildingId, CancellationToken ct = default) =>
        http.GetFromJsonAsync<BuildingSnapshotDto>($"api/inventory/buildings/{buildingId}/snapshot", ApiJson.Options, ct);

    public Task<ApiResult<InventoryReportDto>> SubmitInventoryAsync(SubmitInventoryRequest request, Guid operationId, CancellationToken ct = default) =>
        PostAsync<SubmitInventoryRequest, InventoryReportDto>("api/inventory/reports", request, operationId, ct);

    public async Task<List<InventoryReportDto>> GetInventoryReportsAsync(string? buildingCode = null, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<InventoryReportDto>>(
            $"api/inventory/reports{(buildingCode is null ? "" : $"?buildingCode={Uri.EscapeDataString(buildingCode)}")}",
            ApiJson.Options, ct) ?? [];

    // ---- Maintenance ------------------------------------------------------------
    public async Task<PagedResult<MaintenanceListItemDto>> GetMaintenanceAsync(MaintenanceFilter filter, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{filter.ToQuery()}", ApiJson.Options, ct)
        ?? new PagedResult<MaintenanceListItemDto>([], 0, filter.Skip, filter.Take);

    public Task<MaintenanceRequestDto?> GetMaintenanceAsync(Guid id, CancellationToken ct = default) =>
        http.GetFromJsonAsync<MaintenanceRequestDto>($"api/maintenance/{id}", ApiJson.Options, ct);

    public Task<ApiResult<MaintenanceRequestDto>> CreateMaintenanceAsync(CreateMaintenanceRequest request, Guid operationId, CancellationToken ct = default) =>
        PostAsync<CreateMaintenanceRequest, MaintenanceRequestDto>("api/maintenance", request, operationId, ct);

    public Task<ApiResult<MaintenanceRequestDto>> ChangeMaintenanceStatusAsync(Guid id, ChangeMaintenanceStatusRequest request, Guid operationId, CancellationToken ct = default) =>
        PostAsync<ChangeMaintenanceStatusRequest, MaintenanceRequestDto>($"api/maintenance/{id}/status", request, operationId, ct);

    public async Task<List<LookupDto>> GetTechniciansAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<LookupDto>>("api/maintenance/technicians", ApiJson.Options, ct) ?? [];

    // ---- Attachments / QR -------------------------------------------------------
    public async Task<ApiResult<AttachmentDto>> UploadPhotoAsync(UploadPhotoRequest request, CancellationToken ct = default)
    {
        using var resp = await http.PostAsJsonAsync("api/attachments", request, ApiJson.Options, ct);
        return await ApiResult<AttachmentDto>.FromAsync(resp, ct);
    }

    public Task<RoomQrResolutionDto?> ResolveRoomQrAsync(string token, CancellationToken ct = default) =>
        http.GetFromJsonAsync<RoomQrResolutionDto>($"api/rooms/by-qr/{Uri.EscapeDataString(token)}", ApiJson.Options, ct);

    // ---- Reports (produced by the API; the device never renders reports) --------
    public Task<byte[]> GetReportAsync(string name, string query, string format, CancellationToken ct = default) =>
        http.GetByteArrayAsync($"api/reports/{name}?{query}&format={format}", ct);

    // ---- Helpers ------------------------------------------------------------------
    /// <summary>
    /// The API returns attachment URLs relative to its host; the WebView's own origin is local,
    /// so a relative img src 404s. Resolve against the API base before binding.
    /// </summary>
    public string? AbsoluteUrl(string? relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute)) return null;
        return Uri.TryCreate(relativeOrAbsolute, UriKind.Absolute, out var abs)
            ? abs.ToString()
            : new Uri(BaseAddress, relativeOrAbsolute).ToString();
    }

    private async Task<ApiResult<TResponse>> PostAsync<TRequest, TResponse>(string url, TRequest body, Guid operationId, CancellationToken ct)
    {
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(body, options: ApiJson.Options)
            };
            msg.Headers.Add("Idempotency-Key", operationId.ToString());
            using var resp = await http.SendAsync(msg, ct);
            return await ApiResult<TResponse>.FromAsync(resp, ct);
        }
        catch (HttpRequestException) { return ApiResult<TResponse>.Offline(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<TResponse>.Offline(); }
    }
}
