using System.Net.Http.Json;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.AccessControl;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Dashboard;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Import;
using Accommodation.Contracts.Inquiries;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Notifications;
using Accommodation.Contracts.Public;
using Accommodation.Contracts.Reports;
using Accommodation.Contracts.Settings;
using Accommodation.Contracts.Setup;
using Accommodation.Contracts.Workers;

namespace Accommodation.Web.Services.Api;

/// <summary>
/// Typed client over the shared Web API, scoped per circuit. The BearerTokenHandler adds the session's
/// token and refreshes it; this class only knows routes and DTOs (shared through Accommodation.Contracts).
/// Reads return the value (or null on failure); writes return an ApiResult the form can show.
/// </summary>
public sealed class AccommodationApiClient(HttpClient http)
{
    public Uri BaseAddress => http.BaseAddress!;

    // ---- Me / dashboard ---------------------------------------------------------------------------
    public Task<UserProfileDto?> GetMeAsync(CancellationToken ct = default) => GetAsync<UserProfileDto>("api/me", ct);

    public Task<ApiResult<DashboardSummaryDto>> GetDashboardAsync(string? buildingCode = null, string? siteCode = null, Guid? employerId = null, CancellationToken ct = default) =>
        GetResultAsync<DashboardSummaryDto>($"api/dashboard/summary{Query(("buildingCode", buildingCode), ("siteCode", siteCode), ("employerId", employerId?.ToString()))}", ct);

    // ---- Inventory ----------------------------------------------------------------------------------
    public async Task<List<BuildingDto>> GetMyBuildingsAsync(CancellationToken ct = default) =>
        await GetAsync<List<BuildingDto>>("api/buildings/mine", ct) ?? [];

    public Task<ApiResult<BuildingSnapshotDto>> GetBuildingSnapshotAsync(Guid buildingId, CancellationToken ct = default) =>
        GetResultAsync<BuildingSnapshotDto>($"api/inventory/buildings/{buildingId}/snapshot", ct);

    public async Task<List<InventoryReportDto>> GetInventoryReportsAsync(string? buildingCode = null, CancellationToken ct = default) =>
        await GetAsync<List<InventoryReportDto>>($"api/inventory/reports{Query(("buildingCode", buildingCode))}", ct) ?? [];

    /// <summary>One count with its lines, photos and per-line resolution.</summary>
    public Task<ApiResult<InventoryReportDetailDto>> GetInventoryReportAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<InventoryReportDetailDto>($"api/inventory/reports/{id}", ct);

    /// <summary>Applies the office's decision to discrepancy lines; returns the updated detail.</summary>
    public Task<ApiResult<InventoryReportDetailDto>> ResolveInventoryReportAsync(Guid id, ResolveInventoryReportRequest request, CancellationToken ct = default) =>
        SendAsync<ResolveInventoryReportRequest, InventoryReportDetailDto>(HttpMethod.Post, $"api/inventory/reports/{id}/resolve", request, Guid.NewGuid(), ct);

    // ---- Maintenance --------------------------------------------------------------------------------
    public Task<ApiResult<PagedResult<MaintenanceListItemDto>>> GetMaintenanceAsync(MaintenanceFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<MaintenanceListItemDto>>($"api/maintenance?{filter.ToQuery()}", ct);

    public Task<ApiResult<MaintenanceRequestDto>> GetMaintenanceAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<MaintenanceRequestDto>($"api/maintenance/{id}", ct);

    public Task<ApiResult<MaintenanceRequestDto>> CreateMaintenanceAsync(CreateMaintenanceRequest request, CancellationToken ct = default) =>
        SendAsync<CreateMaintenanceRequest, MaintenanceRequestDto>(HttpMethod.Post, "api/maintenance", request, Guid.NewGuid(), ct);

    public Task<ApiResult<MaintenanceRequestDto>> ChangeMaintenanceStatusAsync(Guid id, ChangeMaintenanceStatusRequest request, CancellationToken ct = default) =>
        SendAsync<ChangeMaintenanceStatusRequest, MaintenanceRequestDto>(HttpMethod.Post, $"api/maintenance/{id}/status", request, Guid.NewGuid(), ct);

    public async Task<List<LookupDto>> GetTechniciansAsync(CancellationToken ct = default) =>
        await GetAsync<List<LookupDto>>("api/maintenance/technicians", ct) ?? [];

    // ---- Preventive maintenance: plans and their scheduled visits (occurrences) ----------------------
    public Task<ApiResult<PagedResult<PreventivePlanDto>>> GetPreventivePlansAsync(PreventivePlanFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<PreventivePlanDto>>($"api/maintenance/preventive/plans?{filter.ToQuery()}", ct);

    public Task<ApiResult<PreventivePlanDto>> GetPreventivePlanAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<PreventivePlanDto>($"api/maintenance/preventive/plans/{id}", ct);

    public Task<ApiResult<PreventivePlanDto>> CreatePreventivePlanAsync(SavePreventivePlanRequest request, CancellationToken ct = default) =>
        SendAsync<SavePreventivePlanRequest, PreventivePlanDto>(HttpMethod.Post, "api/maintenance/preventive/plans", request, Guid.NewGuid(), ct);

    public Task<ApiResult<PreventivePlanDto>> UpdatePreventivePlanAsync(Guid id, SavePreventivePlanRequest request, CancellationToken ct = default) =>
        SendAsync<SavePreventivePlanRequest, PreventivePlanDto>(HttpMethod.Put, $"api/maintenance/preventive/plans/{id}", request, null, ct);

    public Task<ApiResult<Unit>> DeactivatePreventivePlanAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/maintenance/preventive/plans/{id}", ct);

    public Task<ApiResult<PagedResult<PreventiveOccurrenceListItemDto>>> GetPreventiveVisitsAsync(PreventiveOccurrenceFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<PreventiveOccurrenceListItemDto>>($"api/maintenance/preventive/occurrences?{filter.ToQuery()}", ct);

    public Task<ApiResult<PreventiveOccurrenceDto>> GetPreventiveVisitAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<PreventiveOccurrenceDto>($"api/maintenance/preventive/occurrences/{id}", ct);

    public Task<ApiResult<PreventiveOccurrenceDto>> StartPreventiveVisitAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<object, PreventiveOccurrenceDto>(HttpMethod.Post, $"api/maintenance/preventive/occurrences/{id}/start", new { }, Guid.NewGuid(), ct);

    public Task<ApiResult<PreventiveOccurrenceDto>> CompletePreventiveVisitAsync(Guid id, CompletePreventiveOccurrenceRequest request, CancellationToken ct = default) =>
        SendAsync<CompletePreventiveOccurrenceRequest, PreventiveOccurrenceDto>(HttpMethod.Post, $"api/maintenance/preventive/occurrences/{id}/complete", request, Guid.NewGuid(), ct);

    public Task<ApiResult<PreventiveOccurrenceDto>> SkipPreventiveVisitAsync(Guid id, SkipPreventiveOccurrenceRequest request, CancellationToken ct = default) =>
        SendAsync<SkipPreventiveOccurrenceRequest, PreventiveOccurrenceDto>(HttpMethod.Post, $"api/maintenance/preventive/occurrences/{id}/skip", request, Guid.NewGuid(), ct);

    public Task<ApiResult<MaintenanceRequestDto>> RaiseRequestFromVisitAsync(Guid id, RaiseRequestFromOccurrenceRequest request, CancellationToken ct = default) =>
        SendAsync<RaiseRequestFromOccurrenceRequest, MaintenanceRequestDto>(HttpMethod.Post, $"api/maintenance/preventive/occurrences/{id}/raise-request", request, Guid.NewGuid(), ct);

    // ---- Attachments: photos travel as base64 JSON; the API stores them and returns a public URL ---------
    public Task<ApiResult<AttachmentDto>> UploadPhotoAsync(UploadPhotoRequest request, CancellationToken ct = default) =>
        SendAsync<UploadPhotoRequest, AttachmentDto>(HttpMethod.Post, "api/attachments", request, null, ct);

    // ---- Workers ------------------------------------------------------------------------------------
    public Task<ApiResult<PagedResult<WorkerDto>>> GetWorkersAsync(string? search, string? buildingCode, int skip, int take, bool identityExpiring = false, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<WorkerDto>>($"api/workers{Query(("search", search), ("buildingCode", buildingCode), ("identityExpiring", identityExpiring ? "true" : null), ("skip", skip.ToString()), ("take", take.ToString()))}", ct);

    public Task<ApiResult<WorkerDto>> GetWorkerAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<WorkerDto>($"api/workers/{id}", ct);

    public Task<ApiResult<WorkerDto>> CreateWorkerAsync(SaveWorkerRequest request, CancellationToken ct = default) =>
        SendAsync<SaveWorkerRequest, WorkerDto>(HttpMethod.Post, "api/workers", request, Guid.NewGuid(), ct);

    public Task<ApiResult<WorkerDto>> UpdateWorkerAsync(Guid id, SaveWorkerRequest request, CancellationToken ct = default) =>
        SendAsync<SaveWorkerRequest, WorkerDto>(HttpMethod.Put, $"api/workers/{id}", request, null, ct);

    public Task<ApiResult<WorkerDto>> AssignBedAsync(Guid workerId, AssignBedRequest request, CancellationToken ct = default) =>
        SendAsync<AssignBedRequest, WorkerDto>(HttpMethod.Post, $"api/workers/{workerId}/bed", request, Guid.NewGuid(), ct);

    public Task<ApiResult<Unit>> DeactivateWorkerAsync(Guid workerId, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/workers/{workerId}", ct);

    public async Task<List<EmployerDto>> GetEmployersAsync(CancellationToken ct = default) =>
        await GetAsync<List<EmployerDto>>("api/employers", ct) ?? [];

    // ---- Movements: reservations, check-ins, transfers, check-outs and their approval ------------------
    public Task<ApiResult<PagedResult<MovementDto>>> GetMovementsAsync(MovementFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<MovementDto>>($"api/movements?{filter.ToQuery()}", ct);

    public Task<ApiResult<MovementDto>> GetMovementAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<MovementDto>($"api/movements/{id}", ct);

    public Task<ApiResult<PagedResult<MovementDto>>> GetWorkerMovementsAsync(Guid workerId, int skip = 0, int take = 50, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<MovementDto>>($"api/workers/{workerId}/movements?skip={skip}&take={take}", ct);

    /// <summary>Contracted vs. used beds of an employer, so the dialog can warn before an over-contract request.</summary>
    public Task<ApiResult<EmployerCapacityDto>> GetEmployerCapacityAsync(Guid employerId, CancellationToken ct = default) =>
        GetResultAsync<EmployerCapacityDto>($"api/movements/capacity/{employerId}", ct);

    public Task<ApiResult<MovementDto>> RequestMovementAsync(RequestMovementRequest request, CancellationToken ct = default) =>
        SendAsync<RequestMovementRequest, MovementDto>(HttpMethod.Post, "api/movements", request, Guid.NewGuid(), ct);

    public Task<ApiResult<BulkMovementResult>> RequestBulkMovementAsync(BulkMovementRequest request, CancellationToken ct = default) =>
        SendAsync<BulkMovementRequest, BulkMovementResult>(HttpMethod.Post, "api/movements/bulk", request, Guid.NewGuid(), ct);

    public Task<ApiResult<MovementDto>> ApproveMovementAsync(Guid id, string? note, CancellationToken ct = default) =>
        SendAsync<DecideMovementRequest, MovementDto>(HttpMethod.Post, $"api/movements/{id}/approve", new DecideMovementRequest(note), Guid.NewGuid(), ct);

    public Task<ApiResult<MovementDto>> RejectMovementAsync(Guid id, string? note, CancellationToken ct = default) =>
        SendAsync<DecideMovementRequest, MovementDto>(HttpMethod.Post, $"api/movements/{id}/reject", new DecideMovementRequest(note), Guid.NewGuid(), ct);

    public Task<ApiResult<MovementDto>> CancelMovementAsync(Guid id, string? note, CancellationToken ct = default) =>
        SendAsync<DecideMovementRequest, MovementDto>(HttpMethod.Post, $"api/movements/{id}/cancel", new DecideMovementRequest(note), Guid.NewGuid(), ct);

    // ---- Contracts and employers ----------------------------------------------------------------------
    public Task<ApiResult<PagedResult<ContractDto>>> GetContractsAsync(ContractFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<ContractDto>>($"api/contracts?{filter.ToQuery()}", ct);

    public Task<ApiResult<ContractDetailDto>> GetContractAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<ContractDetailDto>($"api/contracts/{id}", ct);

    public async Task<List<ContractDetailDto>> GetExpiringContractsAsync(int? days = null, CancellationToken ct = default) =>
        await GetAsync<List<ContractDetailDto>>($"api/contracts/expiring{Query(("days", days?.ToString()))}", ct) ?? [];

    public Task<ApiResult<ContractDto>> CreateContractAsync(SaveContractRequest request, CancellationToken ct = default) =>
        SendAsync<SaveContractRequest, ContractDto>(HttpMethod.Post, "api/contracts", request, Guid.NewGuid(), ct);

    public Task<ApiResult<ContractDto>> UpdateContractAsync(Guid id, SaveContractRequest request, CancellationToken ct = default) =>
        SendAsync<SaveContractRequest, ContractDto>(HttpMethod.Put, $"api/contracts/{id}", request, null, ct);

    public Task<ApiResult<Unit>> TerminateContractAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/contracts/{id}", ct);

    public Task<ApiResult<EmployerDto>> CreateEmployerAsync(SaveEmployerRequest request, CancellationToken ct = default) =>
        SendAsync<SaveEmployerRequest, EmployerDto>(HttpMethod.Post, "api/employers", request, Guid.NewGuid(), ct);

    public Task<ApiResult<EmployerDto>> UpdateEmployerAsync(Guid id, SaveEmployerRequest request, CancellationToken ct = default) =>
        SendAsync<SaveEmployerRequest, EmployerDto>(HttpMethod.Put, $"api/employers/{id}", request, null, ct);

    // ---- Assets --------------------------------------------------------------------------------------------
    public Task<ApiResult<PagedResult<AssetDto>>> GetAssetsAsync(AssetFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<AssetDto>>($"api/assets?{filter.ToQuery()}", ct);

    public Task<ApiResult<AssetDetailDto>> GetAssetAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<AssetDetailDto>($"api/assets/{id}", ct);

    public Task<ApiResult<AssetDto>> CreateAssetAsync(SaveAssetRequest request, CancellationToken ct = default) =>
        SendAsync<SaveAssetRequest, AssetDto>(HttpMethod.Post, "api/assets", request, Guid.NewGuid(), ct);

    public Task<ApiResult<AssetDto>> UpdateAssetAsync(Guid id, SaveAssetRequest request, CancellationToken ct = default) =>
        SendAsync<SaveAssetRequest, AssetDto>(HttpMethod.Put, $"api/assets/{id}", request, null, ct);

    public Task<ApiResult<Unit>> DeleteAssetAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/assets/{id}", ct);

    // ---- Notifications and preferences ---------------------------------------------------------------
    public Task<ApiResult<PagedResult<NotificationDto>>> GetNotificationsAsync(bool unreadOnly = false, int skip = 0, int take = 25, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<NotificationDto>>($"api/notifications?unreadOnly={unreadOnly.ToString().ToLowerInvariant()}&skip={skip}&take={take}", ct);

    public async Task<int> GetUnreadCountAsync(CancellationToken ct = default) =>
        (await GetAsync<UnreadCountDto>("api/notifications/unread-count", ct))?.Unread ?? 0;

    public Task<ApiResult<NotificationDto>> MarkNotificationReadAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<object, NotificationDto>(HttpMethod.Post, $"api/notifications/{id}/read", new { }, null, ct);

    public Task<ApiResult<UnreadCountDto>> MarkAllNotificationsReadAsync(CancellationToken ct = default) =>
        SendAsync<object, UnreadCountDto>(HttpMethod.Post, "api/notifications/read-all", new { }, null, ct);

    public Task<ApiResult<MyPreferencesDto>> GetMyPreferencesAsync(CancellationToken ct = default) =>
        GetResultAsync<MyPreferencesDto>("api/me/preferences", ct);

    public Task<ApiResult<MyPreferencesDto>> UpdateMyPreferencesAsync(UpdateMyPreferencesRequest request, CancellationToken ct = default) =>
        SendAsync<UpdateMyPreferencesRequest, MyPreferencesDto>(HttpMethod.Put, "api/me/preferences", request, null, ct);

    // ---- Report schedules ---------------------------------------------------------------------------
    public async Task<List<ReportScheduleDto>> GetReportSchedulesAsync(CancellationToken ct = default) =>
        await GetAsync<List<ReportScheduleDto>>("api/reports/schedules", ct) ?? [];

    public Task<ApiResult<ReportScheduleDto>> CreateReportScheduleAsync(SaveReportScheduleRequest request, CancellationToken ct = default) =>
        SendAsync<SaveReportScheduleRequest, ReportScheduleDto>(HttpMethod.Post, "api/reports/schedules", request, Guid.NewGuid(), ct);

    public Task<ApiResult<ReportScheduleDto>> UpdateReportScheduleAsync(Guid id, SaveReportScheduleRequest request, CancellationToken ct = default) =>
        SendAsync<SaveReportScheduleRequest, ReportScheduleDto>(HttpMethod.Put, $"api/reports/schedules/{id}", request, null, ct);

    public Task<ApiResult<Unit>> DeleteReportScheduleAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/reports/schedules/{id}", ct);

    public Task<ApiResult<ReportScheduleDto>> RunReportScheduleAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<object, ReportScheduleDto>(HttpMethod.Post, $"api/reports/schedules/{id}/run", new { }, null, ct);

    // ---- Access control -----------------------------------------------------------------------------------
    public Task<ApiResult<AccessControlSummaryDto>> GetAccessControlSummaryAsync(CancellationToken ct = default) =>
        GetResultAsync<AccessControlSummaryDto>("api/access-control/summary", ct);

    public async Task<List<AccessGroupDto>> GetAccessGroupsAsync(CancellationToken ct = default) =>
        await GetAsync<List<AccessGroupDto>>("api/access-control/groups", ct) ?? [];

    public Task<ApiResult<AccessGroupDto>> CreateAccessGroupAsync(SaveAccessGroupRequest request, CancellationToken ct = default) =>
        SendAsync<SaveAccessGroupRequest, AccessGroupDto>(HttpMethod.Post, "api/access-control/groups", request, Guid.NewGuid(), ct);

    public Task<ApiResult<AccessGroupDto>> UpdateAccessGroupAsync(Guid id, SaveAccessGroupRequest request, CancellationToken ct = default) =>
        SendAsync<SaveAccessGroupRequest, AccessGroupDto>(HttpMethod.Put, $"api/access-control/groups/{id}", request, null, ct);

    public Task<ApiResult<PagedResult<AccessCommandDto>>> GetAccessCommandsAsync(AccessCommandFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<AccessCommandDto>>($"api/access-control/commands?{filter.ToQuery()}", ct);

    public Task<ApiResult<AccessCommandDto>> RetryAccessCommandAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<object, AccessCommandDto>(HttpMethod.Post, $"api/access-control/commands/{id}/retry", new { }, null, ct);

    public Task<ApiResult<AccessCommandDto>> CompleteAccessCommandAsync(Guid id, string? note, CancellationToken ct = default) =>
        SendAsync<CompleteAccessCommandRequest, AccessCommandDto>(HttpMethod.Post, $"api/access-control/commands/{id}/complete", new CompleteAccessCommandRequest(note), null, ct);

    public Task<ApiResult<AccessCommandDto>> CancelAccessCommandAsync(Guid id, string? note, CancellationToken ct = default) =>
        SendAsync<CompleteAccessCommandRequest, AccessCommandDto>(HttpMethod.Post, $"api/access-control/commands/{id}/cancel", new CompleteAccessCommandRequest(note), null, ct);

    public Task<ApiResult<object>> RunAccessControlAsync(CancellationToken ct = default) =>
        SendAsync<object, object>(HttpMethod.Post, "api/access-control/run", new { }, null, ct);

    // ---- Settings -------------------------------------------------------------------------------------
    public Task<ApiResult<SystemSettingsDto>> GetSettingsAsync(CancellationToken ct = default) =>
        GetResultAsync<SystemSettingsDto>("api/settings", ct);

    public Task<ApiResult<SystemSettingsDto>> SaveSettingsAsync(SaveSystemSettingsRequest request, CancellationToken ct = default) =>
        SendAsync<SaveSystemSettingsRequest, SystemSettingsDto>(HttpMethod.Put, "api/settings", request, null, ct);

    /// <summary>The stored Google Maps key for the address card (any signed-in user).</summary>
    public Task<ApiResult<GoogleMapsSettingsDto>> GetGoogleMapsSettingsAsync(CancellationToken ct = default) =>
        GetResultAsync<GoogleMapsSettingsDto>("api/settings/maps", ct);

    // ---- Setup reference lists ----------------------------------------------------------------------
    public async Task<List<LookupItemDto>> GetLookupsAsync(CancellationToken ct = default) =>
        await GetAsync<List<LookupItemDto>>("api/setup/lookups", ct) ?? [];

    public Task<ApiResult<List<LookupItemDto>>> GetLookupsAsync(LookupKind kind, CancellationToken ct = default) =>
        GetResultAsync<List<LookupItemDto>>($"api/setup/lookups/{kind}", ct);

    public Task<ApiResult<LookupItemDto>> CreateLookupAsync(LookupKind kind, SaveLookupItemRequest request, CancellationToken ct = default) =>
        SendAsync<SaveLookupItemRequest, LookupItemDto>(HttpMethod.Post, $"api/setup/lookups/{kind}", request, Guid.NewGuid(), ct);

    public Task<ApiResult<LookupItemDto>> UpdateLookupAsync(LookupKind kind, Guid id, SaveLookupItemRequest request, CancellationToken ct = default) =>
        SendAsync<SaveLookupItemRequest, LookupItemDto>(HttpMethod.Put, $"api/setup/lookups/{kind}/{id}", request, null, ct);

    public Task<ApiResult<Unit>> DeleteLookupAsync(LookupKind kind, Guid id, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/setup/lookups/{kind}/{id}", ct);

    // ---- Setup › Email account and e-mail log (EmailSetup) --------------------------------------------
    public Task<ApiResult<EmailAccountSettingsDto>> GetEmailAccountAsync(CancellationToken ct = default) =>
        GetResultAsync<EmailAccountSettingsDto>("api/settings/email", ct);

    public Task<ApiResult<EmailAccountSettingsDto>> SaveEmailAccountAsync(SaveEmailAccountSettingsRequest request, CancellationToken ct = default) =>
        SendAsync<SaveEmailAccountSettingsRequest, EmailAccountSettingsDto>(HttpMethod.Put, "api/settings/email", request, null, ct);

    public Task<ApiResult<SendTestEmailResultDto>> SendTestEmailAsync(string to, CancellationToken ct = default) =>
        SendAsync<SendTestEmailRequest, SendTestEmailResultDto>(HttpMethod.Post, "api/settings/email/test", new SendTestEmailRequest(to), Guid.NewGuid(), ct);

    public Task<ApiResult<PagedResult<EmailMessageDto>>> GetEmailOutboxAsync(EmailOutboxFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<EmailMessageDto>>($"api/settings/email/outbox?{filter.ToQuery()}", ct);

    public Task<ApiResult<EmailOutboxSummaryDto>> GetEmailOutboxSummaryAsync(CancellationToken ct = default) =>
        GetResultAsync<EmailOutboxSummaryDto>("api/settings/email/outbox/summary", ct);

    public Task<ApiResult<EmailMessageDetailDto>> GetEmailMessageAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<EmailMessageDetailDto>($"api/settings/email/outbox/{id}", ct);

    public Task<ApiResult<EmailMessageDto>> RetryEmailAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<object, EmailMessageDto>(HttpMethod.Post, $"api/settings/email/outbox/{id}/retry", new { }, Guid.NewGuid(), ct);

    // ---- Setup › Notifications (NotificationSetup) and My notifications ------------------------------
    public async Task<List<NotificationEventDto>> GetNotificationEventsAsync(CancellationToken ct = default) =>
        await GetAsync<List<NotificationEventDto>>("api/setup/notifications", ct) ?? [];

    public Task<ApiResult<NotificationEventDto>> SaveNotificationEventAsync(string key, SaveNotificationEventRequest request, CancellationToken ct = default) =>
        SendAsync<SaveNotificationEventRequest, NotificationEventDto>(HttpMethod.Put, $"api/setup/notifications/{Uri.EscapeDataString(key)}", request, null, ct);

    public Task<ApiResult<NotificationEventDto>> ResetNotificationEventAsync(string key, CancellationToken ct = default) =>
        SendAsync<object, NotificationEventDto>(HttpMethod.Post, $"api/setup/notifications/{Uri.EscapeDataString(key)}/reset", new { }, Guid.NewGuid(), ct);

    public Task<ApiResult<NotificationPreviewDto>> PreviewNotificationAsync(string key, NotificationPreviewRequest request, CancellationToken ct = default) =>
        SendAsync<NotificationPreviewRequest, NotificationPreviewDto>(HttpMethod.Post, $"api/setup/notifications/{Uri.EscapeDataString(key)}/preview", request, null, ct);

    public Task<ApiResult<MyNotificationPreferencesDto>> GetMyNotificationPreferencesAsync(CancellationToken ct = default) =>
        GetResultAsync<MyNotificationPreferencesDto>("api/me/notification-preferences", ct);

    public Task<ApiResult<MyNotificationPreferencesDto>> SaveMyNotificationPreferencesAsync(UpdateMyNotificationPreferencesRequest request, CancellationToken ct = default) =>
        SendAsync<UpdateMyNotificationPreferencesRequest, MyNotificationPreferencesDto>(HttpMethod.Put, "api/me/notification-preferences", request, null, ct);

    // ---- Setup › Localization (the bundle itself is read by LocalizationStore on the plain client) -----
    public Task<ApiResult<PagedResult<LocalizationResourceDto>>> SearchLocalizationAsync(string? search, bool missingArabic, bool customized, int skip, int take, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<LocalizationResourceDto>>("api/setup/localization" + Query(("search", search), ("missingArabic", missingArabic ? "true" : null), ("customized", customized ? "true" : null), ("skip", skip.ToString()), ("take", take.ToString())), ct);

    public Task<ApiResult<LocalizationResourceDto>> UpdateLocalizationAsync(string key, SaveLocalizationRequest request, CancellationToken ct = default) =>
        SendAsync<SaveLocalizationRequest, LocalizationResourceDto>(HttpMethod.Put, $"api/setup/localization/{Uri.EscapeDataString(key)}", request, null, ct);

    public Task<ApiResult<LocalizationResourceDto>> ResetLocalizationAsync(string key, CancellationToken ct = default) =>
        SendAsync<LocalizationResourceDto>(HttpMethod.Post, $"api/setup/localization/{Uri.EscapeDataString(key)}/reset", ct);

    // ---- Public QR form (anonymous; the circuit has no session, so no bearer token is sent) ----------
    public async Task<List<LookupItemDto>> GetPublicMaintenanceCategoriesAsync(CancellationToken ct = default) =>
        await GetAsync<List<LookupItemDto>>("api/public/maintenance-categories", ct) ?? [];
    public Task<ApiResult<PublicRoomDto>> GetPublicRoomAsync(string token, CancellationToken ct = default) =>
        GetResultAsync<PublicRoomDto>($"api/public/rooms/{Uri.EscapeDataString(token)}", ct);

    public Task<ApiResult<PublicIssueReceiptDto>> ReportPublicIssueAsync(string token, PublicIssueRequest request, CancellationToken ct = default) =>
        SendAsync<PublicIssueRequest, PublicIssueReceiptDto>(HttpMethod.Post, $"api/public/rooms/{Uri.EscapeDataString(token)}/issues", request, null, ct);

    // ---- Inquiries (worker data with bed end date, movement history): paged JSON for the grid, files for export ----
    public Task<ApiResult<PagedResult<WorkerBedInquiryRowDto>>> GetWorkerBedInquiryAsync(WorkerInquiryFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<WorkerBedInquiryRowDto>>($"api/inquiries/worker-beds?{filter.ToQuery()}", ct);

    public Task<ApiResult<WorkerMovementInquiryResultDto>> GetWorkerMovementInquiryAsync(WorkerInquiryFilter filter, CancellationToken ct = default) =>
        GetResultAsync<WorkerMovementInquiryResultDto>($"api/inquiries/worker-movements?{filter.ToQuery()}", ct);

    /// <summary><paramref name="inquiry"/> is "worker-beds" or "worker-movements"; the file carries the same filters as the grid and headings in filter.Lang.</summary>
    public Task<ApiResult<ReportFile>> ExportInquiryAsync(string inquiry, string format, WorkerInquiryFilter filter, CancellationToken ct = default) =>
        DownloadFileAsync($"api/inquiries/{inquiry}/export?format={Uri.EscapeDataString(format)}&{filter.ToQuery(paged: false)}", $"{inquiry}-{DateTime.Now:yyyyMMdd-HHmm}.{format}", ct);

    // ---- Reports (produced by the API; the browser only downloads) ----------------------------------
    public async Task<List<ReportDefinitionDto>> GetReportDefinitionsAsync(CancellationToken ct = default) =>
        await GetAsync<List<ReportDefinitionDto>>("api/reports", ct) ?? [];

    public sealed record ReportFile(byte[] Bytes, string FileName, string ContentType);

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
        catch (HttpRequestException) { return ApiResult<ReportFile>.Unreachable(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<ReportFile>.Unreachable(); }
    }

    // ---- Administration: users ----------------------------------------------------------------------
    public Task<ApiResult<PagedResult<UserDto>>> GetUsersAsync(UserFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<UserDto>>($"api/admin/users?{filter.ToQuery()}", ct);

    public Task<ApiResult<UserDto>> GetUserAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<UserDto>($"api/admin/users/{id}", ct);

    public Task<ApiResult<UserDto>> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default) =>
        SendAsync<CreateUserRequest, UserDto>(HttpMethod.Post, "api/admin/users", request, Guid.NewGuid(), ct);

    public Task<ApiResult<UserDto>> UpdateUserAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default) =>
        SendAsync<UpdateUserRequest, UserDto>(HttpMethod.Put, $"api/admin/users/{id}", request, null, ct);

    public Task<ApiResult<UserDto>> SetUserRolesAsync(Guid id, SetUserRolesRequest request, CancellationToken ct = default) =>
        SendAsync<SetUserRolesRequest, UserDto>(HttpMethod.Put, $"api/admin/users/{id}/roles", request, null, ct);

    public Task<ApiResult<UserDto>> SetUserBuildingsAsync(Guid id, SetUserBuildingsRequest request, CancellationToken ct = default) =>
        SendAsync<SetUserBuildingsRequest, UserDto>(HttpMethod.Put, $"api/admin/users/{id}/buildings", request, null, ct);

    public Task<ApiResult<UserDto>> SetUserActiveAsync(Guid id, bool isActive, CancellationToken ct = default) =>
        SendAsync<SetUserActiveRequest, UserDto>(HttpMethod.Put, $"api/admin/users/{id}/active", new SetUserActiveRequest(isActive), null, ct);

    public Task<ApiResult<Unit>> SetUserPasswordAsync(Guid id, string newPassword, CancellationToken ct = default) =>
        SendAsync<SetPasswordRequest, Unit>(HttpMethod.Put, $"api/admin/users/{id}/password", new SetPasswordRequest(newPassword), null, ct);

    /// <summary>Estate-wide audit log with filters, newest first.</summary>
    public Task<ApiResult<PagedResult<AuditEntryDto>>> GetAuditLogAsync(AuditFilter filter, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{filter.ToQuery()}", ct);

    /// <summary>Audit history of a user: actions they performed and changes made to their account, newest first.</summary>
    public Task<ApiResult<PagedResult<AuditEntryDto>>> GetUserAuditAsync(Guid id, string? action, int skip, int take, CancellationToken ct = default) =>
        GetResultAsync<PagedResult<AuditEntryDto>>($"api/admin/users/{id}/audit{Query(("action", action), ("skip", skip.ToString()), ("take", take.ToString()))}", ct);

    // ---- Administration: roles & permissions ---------------------------------------------------------
    public async Task<List<RoleDto>> GetRolesAsync(CancellationToken ct = default) =>
        await GetAsync<List<RoleDto>>("api/admin/roles", ct) ?? [];

    public Task<ApiResult<RoleDto>> GetRoleAsync(Guid id, CancellationToken ct = default) =>
        GetResultAsync<RoleDto>($"api/admin/roles/{id}", ct);

    public async Task<List<PermissionDto>> GetPermissionsAsync(CancellationToken ct = default) =>
        await GetAsync<List<PermissionDto>>("api/admin/permissions", ct) ?? [];

    public Task<ApiResult<RoleDto>> CreateRoleAsync(SaveRoleRequest request, CancellationToken ct = default) =>
        SendAsync<SaveRoleRequest, RoleDto>(HttpMethod.Post, "api/admin/roles", request, Guid.NewGuid(), ct);

    public Task<ApiResult<RoleDto>> UpdateRoleAsync(Guid id, SaveRoleRequest request, CancellationToken ct = default) =>
        SendAsync<SaveRoleRequest, RoleDto>(HttpMethod.Put, $"api/admin/roles/{id}", request, null, ct);

    public Task<ApiResult<Unit>> DeleteRoleAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<Unit>(HttpMethod.Delete, $"api/admin/roles/{id}", ct);

    // ---- Data migration (Excel templates and imports) -----------------------------------------------
    public async Task<List<ImportDatasetDto>> GetImportDatasetsAsync(CancellationToken ct = default) =>
        await GetAsync<List<ImportDatasetDto>>("api/import/datasets", ct) ?? [];

    public Task<ApiResult<ReportFile>> DownloadImportTemplateAsync(ImportDataset dataset, CancellationToken ct = default) =>
        DownloadFileAsync($"api/import/{dataset}/template", $"migration-{dataset.ToString().ToLowerInvariant()}-template.xlsx", ct);

    /// <summary>Checks (dryRun) or loads a filled template. A fresh idempotency key per call: every check is a new request.</summary>
    public Task<ApiResult<ImportResult>> ImportAsync(ImportDataset dataset, ImportRequest request, CancellationToken ct = default) =>
        SendAsync<ImportRequest, ImportResult>(HttpMethod.Post, $"api/import/{dataset}", request, Guid.NewGuid(), ct);

    private async Task<ApiResult<ReportFile>> DownloadFileAsync(string url, string fallbackName, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return await ApiResult<ReportFile>.FromAsync(resp, ct);
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            var fileName = resp.Content.Headers.ContentDisposition?.FileNameStar ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? fallbackName;
            var contentType = resp.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            return new ApiResult<ReportFile>(new ReportFile(bytes, fileName, contentType), (int)resp.StatusCode, null, null, null);
        }
        catch (HttpRequestException) { return ApiResult<ReportFile>.Unreachable(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<ReportFile>.Unreachable(); }
    }

    // ---- Worker documents (sensitive; the API streams them, nothing is a public file) ------------------
    public async Task<List<WorkerDocumentDto>> GetWorkerDocumentsAsync(Guid workerId, CancellationToken ct = default) => await GetAsync<List<WorkerDocumentDto>>($"api/workers/{workerId}/documents", ct) ?? [];
    public Task<ApiResult<WorkerDocumentDto>> UploadWorkerDocumentAsync(Guid workerId, UploadWorkerDocumentRequest r, CancellationToken ct = default) => SendAsync<UploadWorkerDocumentRequest, WorkerDocumentDto>(HttpMethod.Post, $"api/workers/{workerId}/documents", r, Guid.NewGuid(), ct);
    public Task<ApiResult<Unit>> DeleteWorkerDocumentAsync(Guid workerId, Guid docId, CancellationToken ct = default) => SendAsync<Unit>(HttpMethod.Delete, $"api/workers/{workerId}/documents/{docId}", ct);
    public Task<ApiResult<ReportFile>> DownloadWorkerDocumentAsync(Guid workerId, Guid docId, string fileName, CancellationToken ct = default) => DownloadFileAsync($"api/workers/{workerId}/documents/{docId}/content", fileName, ct);

    // ---- Estate setup (sites, buildings, floors, rooms, beds) and bed recommendations ---------------
    public async Task<List<SiteDetailDto>> GetSitesAsync(CancellationToken ct = default) => await GetAsync<List<SiteDetailDto>>("api/estate/sites", ct) ?? [];
    public Task<ApiResult<SiteDetailDto>> CreateSiteAsync(SaveSiteRequest r, CancellationToken ct = default) => SendAsync<SaveSiteRequest, SiteDetailDto>(HttpMethod.Post, "api/estate/sites", r, Guid.NewGuid(), ct);
    public Task<ApiResult<SiteDetailDto>> UpdateSiteAsync(Guid id, SaveSiteRequest r, CancellationToken ct = default) => SendAsync<SaveSiteRequest, SiteDetailDto>(HttpMethod.Put, $"api/estate/sites/{id}", r, null, ct);
    public Task<ApiResult<Unit>> DeleteSiteAsync(Guid id, CancellationToken ct = default) => SendAsync<Unit>(HttpMethod.Delete, $"api/estate/sites/{id}", ct);
    public async Task<List<EstateBuildingDto>> GetEstateBuildingsAsync(Guid? siteId = null, CancellationToken ct = default) => await GetAsync<List<EstateBuildingDto>>($"api/estate/buildings{Query(("siteId", siteId?.ToString()))}", ct) ?? [];
    public Task<ApiResult<EstateBuildingDto>> CreateBuildingAsync(SaveBuildingRequest r, CancellationToken ct = default) => SendAsync<SaveBuildingRequest, EstateBuildingDto>(HttpMethod.Post, "api/estate/buildings", r, Guid.NewGuid(), ct);
    public Task<ApiResult<EstateBuildingDto>> UpdateBuildingAsync(Guid id, SaveBuildingRequest r, CancellationToken ct = default) => SendAsync<SaveBuildingRequest, EstateBuildingDto>(HttpMethod.Put, $"api/estate/buildings/{id}", r, null, ct);
    public Task<ApiResult<Unit>> DeleteBuildingAsync(Guid id, CancellationToken ct = default) => SendAsync<Unit>(HttpMethod.Delete, $"api/estate/buildings/{id}", ct);
    public Task<ApiResult<FloorDto>> CreateFloorAsync(Guid buildingId, SaveFloorRequest r, CancellationToken ct = default) => SendAsync<SaveFloorRequest, FloorDto>(HttpMethod.Post, $"api/estate/buildings/{buildingId}/floors", r, Guid.NewGuid(), ct);
    public Task<ApiResult<FloorDto>> UpdateFloorAsync(Guid id, SaveFloorRequest r, CancellationToken ct = default) => SendAsync<SaveFloorRequest, FloorDto>(HttpMethod.Put, $"api/estate/floors/{id}", r, null, ct);
    public Task<ApiResult<Unit>> DeleteFloorAsync(Guid id, CancellationToken ct = default) => SendAsync<Unit>(HttpMethod.Delete, $"api/estate/floors/{id}", ct);
    public Task<ApiResult<RoomDto>> CreateRoomAsync(Guid buildingId, SaveRoomRequest r, CancellationToken ct = default) => SendAsync<SaveRoomRequest, RoomDto>(HttpMethod.Post, $"api/estate/buildings/{buildingId}/rooms", r, Guid.NewGuid(), ct);
    public Task<ApiResult<RoomDto>> UpdateRoomAsync(Guid id, SaveRoomRequest r, CancellationToken ct = default) => SendAsync<SaveRoomRequest, RoomDto>(HttpMethod.Put, $"api/estate/rooms/{id}", r, null, ct);
    public Task<ApiResult<Unit>> DeleteRoomAsync(Guid id, CancellationToken ct = default) => SendAsync<Unit>(HttpMethod.Delete, $"api/estate/rooms/{id}", ct);
    public Task<ApiResult<BedDto>> CreateBedAsync(Guid roomId, SaveBedRequest r, CancellationToken ct = default) => SendAsync<SaveBedRequest, BedDto>(HttpMethod.Post, $"api/estate/rooms/{roomId}/beds", r, Guid.NewGuid(), ct);
    public Task<ApiResult<BedDto>> UpdateBedAsync(Guid id, SaveBedRequest r, CancellationToken ct = default) => SendAsync<SaveBedRequest, BedDto>(HttpMethod.Put, $"api/estate/beds/{id}", r, null, ct);
    public Task<ApiResult<Unit>> DeleteBedAsync(Guid id, CancellationToken ct = default) => SendAsync<Unit>(HttpMethod.Delete, $"api/estate/beds/{id}", ct);
    public Task<ApiResult<BulkBedsResult>> BulkBedsAsync(Guid buildingId, BulkBedsRequest r, CancellationToken ct = default) => SendAsync<BulkBedsRequest, BulkBedsResult>(HttpMethod.Post, $"api/estate/buildings/{buildingId}/beds/bulk", r, Guid.NewGuid(), ct);
    public async Task<List<BedRecommendationDto>> RecommendBedsAsync(Guid workerId, Guid? buildingId = null, CancellationToken ct = default) =>
        await GetAsync<List<BedRecommendationDto>>($"api/beds/recommend?workerId={workerId}{(buildingId is null ? "" : $"&buildingId={buildingId}")}", ct) ?? [];

    // ---- Helpers --------------------------------------------------------------------------------------
    /// <summary>Attachment URLs come back relative to the API host; resolve them before binding an img src.</summary>
    public string? AbsoluteUrl(string? relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute)) return null;
        return Uri.TryCreate(relativeOrAbsolute, UriKind.Absolute, out var abs)
            ? abs.ToString()
            : new Uri(BaseAddress, relativeOrAbsolute).ToString();
    }

    private static string Query(params (string Key, string? Value)[] parts)
    {
        var q = string.Join('&', parts.Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value!)}"));
        return q.Length == 0 ? "" : "?" + q;
    }

    private async Task<T?> GetAsync<T>(string url, CancellationToken ct)
    {
        try { return await http.GetFromJsonAsync<T>(url, ApiJson.Options, ct); }
        catch (HttpRequestException) { return default; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return default; }
    }

    private async Task<ApiResult<T>> GetResultAsync<T>(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(url, ct);
            return await ApiResult<T>.FromAsync(resp, ct);
        }
        catch (HttpRequestException) { return ApiResult<T>.Unreachable(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<T>.Unreachable(); }
    }

    private async Task<ApiResult<TResponse>> SendAsync<TRequest, TResponse>(HttpMethod method, string url, TRequest body, Guid? idempotencyKey, CancellationToken ct)
    {
        try
        {
            using var msg = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: ApiJson.Options) };
            if (idempotencyKey is { } key) msg.Headers.Add("Idempotency-Key", key.ToString());
            using var resp = await http.SendAsync(msg, ct);
            return await ApiResult<TResponse>.FromAsync(resp, ct);
        }
        catch (HttpRequestException) { return ApiResult<TResponse>.Unreachable(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<TResponse>.Unreachable(); }
    }

    private async Task<ApiResult<TResponse>> SendAsync<TResponse>(HttpMethod method, string url, CancellationToken ct)
    {
        try
        {
            using var msg = new HttpRequestMessage(method, url);
            using var resp = await http.SendAsync(msg, ct);
            return await ApiResult<TResponse>.FromAsync(resp, ct);
        }
        catch (HttpRequestException) { return ApiResult<TResponse>.Unreachable(); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return ApiResult<TResponse>.Unreachable(); }
    }
}
