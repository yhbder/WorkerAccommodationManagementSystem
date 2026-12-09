using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Maintenance;

public sealed record MaintenanceRequestDto(
    Guid Id,
    string Number,
    Guid BuildingId,
    string BuildingCode,
    string BuildingName,
    Guid? RoomId,
    string? RoomNumber,
    Guid? BedId,
    string? BedCode,
    Guid? AssetId,
    string? AssetTag,
    string? AssetName,
    string Category,
    MaintenancePriority Priority,
    MaintenanceStatus Status,
    string Description,
    string? ReportedBy,
    DateTimeOffset ReportedAt,
    DateTimeOffset? DueAt,
    bool IsOverdue,
    Guid? TechnicianId,
    string? TechnicianName,
    decimal? Cost,
    bool AffectsBedAvailability,
    IReadOnlyList<AttachmentDto> Photos,
    IReadOnlyList<MaintenanceEventDto> Timeline);

public sealed record MaintenanceEventDto(
    DateTimeOffset At,
    string By,
    MaintenanceStatus? Status,
    string Text,
    /// <summary>Message code the office app localises (resource E.{Code}); null for a free-text note. Text stays the English fallback.</summary>
    string? Code = null,
    /// <summary>Format arguments for the code; "@Enum.Member" arguments are enum labels the client localises.</summary>
    IReadOnlyList<string>? Args = null);

public sealed record MaintenanceListItemDto(
    Guid Id,
    string Number,
    string BuildingCode,
    string? RoomNumber,
    string Category,
    MaintenancePriority Priority,
    MaintenanceStatus Status,
    string Description,
    DateTimeOffset ReportedAt,
    DateTimeOffset? DueAt,
    bool IsOverdue,
    string? TechnicianName);

public sealed record CreateMaintenanceRequest(
    Guid BuildingId,
    Guid? RoomId,
    Guid? BedId,
    string Category,
    MaintenancePriority Priority,
    string Description,
    bool AffectsBedAvailability,
    IReadOnlyList<Guid>? AttachmentIds,
    Guid? AssetId = null);

public sealed record ChangeMaintenanceStatusRequest(
    MaintenanceStatus Status,
    Guid? TechnicianId,
    string? Note,
    decimal? Cost,
    IReadOnlyList<Guid>? AttachmentIds);

public sealed class MaintenanceFilter
{
    public bool AssignedToMe { get; set; }
    public MaintenanceStatus? Status { get; set; }
    public string? BuildingCode { get; set; }
    public bool? Overdue { get; set; }
    public string? Search { get; set; }
    public Guid? AssetId { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;
    public string? SortBy { get; set; }
    public bool SortDesc { get; set; }

    public string ToQuery()
    {
        var parts = new List<string>();
        if (AssignedToMe) parts.Add("assignedToMe=true");
        if (Status is not null) parts.Add($"status={Status}");
        if (!string.IsNullOrWhiteSpace(BuildingCode)) parts.Add($"buildingCode={Uri.EscapeDataString(BuildingCode)}");
        if (Overdue is not null) parts.Add($"overdue={Overdue.Value.ToString().ToLowerInvariant()}");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        if (AssetId is not null) parts.Add($"assetId={AssetId}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        if (!string.IsNullOrWhiteSpace(SortBy)) parts.Add($"sortBy={Uri.EscapeDataString(SortBy)}&sortDesc={SortDesc.ToString().ToLowerInvariant()}");
        return string.Join('&', parts);
    }
}

/// <summary>Resolved from a scanned room QR code.</summary>
public sealed record RoomQrResolutionDto(Guid RoomId, string RoomNumber, Guid BuildingId, string BuildingCode, string BuildingName, int FloorNumber);
