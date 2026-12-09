using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Dashboard;
using Accommodation.Contracts.Diagnostics;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Reports;
using Accommodation.Contracts.Setup;
using Accommodation.Contracts.Settings;

namespace Accommodation.Mobile.Services.Api;

/// <summary>
/// Typed client over the shared Web API. The AuthHeaderHandler adds the bearer token and
/// refreshes it; this class only knows routes and DTOs (shared through Accommodation.Contracts).
/// Writes carry a client-generated operation id as Idempotency-Key so retries are safe.
/// </summary>
public sealed class AccommodationApiClient(HttpClient http, ApiEnvironmentService env)
{
    /// <summary>The environment chosen now, not the HttpClient's creation-time base (see ApiBaseAddressHandler).</summary>
    public Uri BaseAddress => env.BaseAddress;

    // ---- Me / dashboard --------------------------------------------------------
    public Task<UserProfileDto?> GetMeAsync(CancellationToken ct = default) =>
        http.GetFromJsonAsync<UserProfileDto>("api/me", ApiJson.Options, ct);

    public Task<DashboardSummaryDto?> GetDashboardAsync(string? buildingCode = null, CancellationToken ct = default) =>
        http.GetFromJsonAsync<DashboardSummaryDto>(
            $"api/dashboard/summary{(buildingCode is null ? "" : $"?buildingCode={Uri.EscapeDataString(buildingCode)}")}",
            ApiJson.Options, ct);

    // ---- Settings --------------------------------------------------------------
    /// <summary>The Google Maps browser key the office entered under Settings (ApiKey null when none is stored).</summary>
    public Task<GoogleMapsSettingsDto?> GetGoogleMapsSettingsAsync(CancellationToken ct = default) =>
        http.GetFromJsonAsync<GoogleMapsSettingsDto>("api/settings/maps", ApiJson.Options, ct);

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

    // ---- Setup lookups (office-managed reference lists) ----------------------------
    /// <summary>Every list in one call, retired items included, so a code already on an old row still gets its name.</summary>
    public async Task<List<LookupItemDto>> GetLookupsAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<LookupItemDto>>("api/setup/lookups", ApiJson.Options, ct) ?? [];

    /// <summary>The editable texts; null when the server still has <paramref name="version"/> (304) so the caller keeps its copy.</summary>
    public async Task<LocalizationBundleDto?> GetLocalizationAsync(string? version, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/localization");
        if (version is not null) request.Headers.TryAddWithoutValidation("If-None-Match", $"\"{version}\"");
        using var resp = await http.SendAsync(request, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotModified) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<LocalizationBundleDto>(ApiJson.Options, ct);
    }

    // ---- Preventive maintenance ---------------------------------------------------
    private const string Preventive = "api/maintenance/preventive";

    public async Task<PagedResult<PreventiveOccurrenceListItemDto>> GetPreventiveOccurrencesAsync(PreventiveOccurrenceFilter filter, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"{Preventive}/occurrences?{filter.ToQuery()}", ApiJson.Options, ct)
        ?? new PagedResult<PreventiveOccurrenceListItemDto>([], 0, filter.Skip, filter.Take);

    public Task<PreventiveOccurrenceDto?> GetPreventiveOccurrenceAsync(Guid id, CancellationToken ct = default) =>
        http.GetFromJsonAsync<PreventiveOccurrenceDto>($"{Preventive}/occurrences/{id}", ApiJson.Options, ct);

    public async Task<PagedResult<PreventivePlanDto>> GetPreventivePlansAsync(PreventivePlanFilter filter, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<PagedResult<PreventivePlanDto>>($"{Preventive}/plans?{filter.ToQuery()}", ApiJson.Options, ct)
        ?? new PagedResult<PreventivePlanDto>([], 0, filter.Skip, filter.Take);

    public Task<ApiResult<PreventiveOccurrenceDto>> StartPreventiveAsync(Guid id, Guid operationId, CancellationToken ct = default) =>
        PostAsync<object, PreventiveOccurrenceDto>($"{Preventive}/occurrences/{id}/start", new { }, operationId, ct);

    public Task<ApiResult<PreventiveOccurrenceDto>> CompletePreventiveAsync(Guid id, CompletePreventiveOccurrenceRequest request, Guid operationId, CancellationToken ct = default) =>
        PostAsync<CompletePreventiveOccurrenceRequest, PreventiveOccurrenceDto>($"{Preventive}/occurrences/{id}/complete", request, operationId, ct);

    public Task<ApiResult<PreventiveOccurrenceDto>> SkipPreventiveAsync(Guid id, SkipPreventiveOccurrenceRequest request, Guid operationId, CancellationToken ct = default) =>
        PostAsync<SkipPreventiveOccurrenceRequest, PreventiveOccurrenceDto>($"{Preventive}/occurrences/{id}/skip", request, operationId, ct);

    public Task<ApiResult<MaintenanceRequestDto>> RaiseRequestFromPreventiveAsync(Guid id, RaiseRequestFromOccurrenceRequest request, Guid operationId, CancellationToken ct = default) =>
        PostAsync<RaiseRequestFromOccurrenceRequest, MaintenanceRequestDto>($"{Preventive}/occurrences/{id}/raise-request", request, operationId, ct);

    // ---- Attachments / QR -------------------------------------------------------
    public async Task<ApiResult<AttachmentDto>> UploadPhotoAsync(UploadPhotoRequest request, CancellationToken ct = default)
    {
        using var resp = await http.PostAsJsonAsync("api/attachments", request, ApiJson.Options, ct);
        return await ApiResult<AttachmentDto>.FromAsync(resp, ct);
    }

    public Task<RoomQrResolutionDto?> ResolveRoomQrAsync(string token, CancellationToken ct = default) =>
        http.GetFromJsonAsync<RoomQrResolutionDto>($"api/rooms/by-qr/{Uri.EscapeDataString(token)}", ApiJson.Options, ct);

    // ---- Reports (produced by the API; the device never renders reports) --------
    public async Task<List<ReportDefinitionDto>> GetReportDefinitionsAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<ReportDefinitionDto>>("api/reports", ApiJson.Options, ct) ?? [];

    public sealed record ReportFile(byte[] Bytes, string FileName, string ContentType);

    /// <summary>Downloads a rendered report. Parameters are sent as query string values.</summary>
    public async Task<ApiResult<ReportFile>> DownloadReportAsync(string name, string format, IDictionary<string, string> parameters, CancellationToken ct = default)
    {
        var query = string.Join('&', parameters
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}")
            .Append($"format={Uri.EscapeDataString(format)}"));
        try
        {
            using var resp = await http.GetAsync($"api/reports/{Uri.EscapeDataString(name)}?{query}", HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return await ApiResult<ReportFile>.FromAsync(resp, ct);

            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar
                           ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                           ?? $"{name}-{DateTime.Now:yyyyMMdd-HHmm}.{format}";
            var contentType = resp.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            return new ApiResult<ReportFile>(new ReportFile(bytes, fileName, contentType), (int)resp.StatusCode, null, null, null);
        }
        catch (HttpRequestException) { return ApiResult<ReportFile>.Offline(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<ReportFile>.Offline(); }
    }

    // ---- Diagnostics (crash files written by CrashReporter, posted on the next start) ----
    public async Task<ApiResult<object>> PostClientLogAsync(ClientLogRequest report, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.PostAsJsonAsync("api/client-logs", report, ApiJson.Options, ct);
            return await ApiResult<object>.FromAsync(resp, ct);
        }
        catch (HttpRequestException) { return ApiResult<object>.Offline(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<object>.Offline(); }
    }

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
