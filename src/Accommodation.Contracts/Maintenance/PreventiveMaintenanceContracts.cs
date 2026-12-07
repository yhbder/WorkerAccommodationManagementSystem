using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Maintenance;

/// <summary>How often a preventive plan recurs; <c>Interval</c> multiplies it (every 2 weeks = Weekly × 2).</summary>
public enum PreventiveFrequency
{
    Daily,
    Weekly,
    Monthly,
    Quarterly,
    SemiAnnual,
    Annual
}

/// <summary>
/// Stored states of one scheduled visit. "Overdue" is not stored: it is derived
/// (open occurrence whose due time has passed) and exposed as <c>IsOverdue</c>.
/// </summary>
public enum PreventiveOccurrenceStatus
{
    Scheduled,
    InProgress,
    Completed,
    Skipped
}

/// <summary>One checklist line of an occurrence with its tick state.</summary>
public sealed record PreventiveChecklistItemDto(string Text, bool Done);

public sealed record PreventivePlanDto(
    Guid Id,
    string Title,
    string? Description,
    MaintenanceCategory Category,
    Guid BuildingId,
    string BuildingCode,
    string BuildingName,
    Guid? RoomId,
    string? RoomNumber,
    string? AssetTag,
    PreventiveFrequency Frequency,
    int Interval,
    DateOnly StartDate,
    DateTimeOffset? NextDueAt,
    Guid? TechnicianId,
    string? TechnicianName,
    IReadOnlyList<string> Checklist,
    bool IsActive,
    DateTimeOffset CreatedAt,
    int OpenOccurrences,
    int CompletedOccurrences);

/// <summary>Create and update share one body; the API recomputes the next due date on save.</summary>
public sealed record SavePreventivePlanRequest(
    string Title,
    string? Description,
    MaintenanceCategory Category,
    Guid BuildingId,
    Guid? RoomId,
    string? AssetTag,
    PreventiveFrequency Frequency,
    int Interval,
    DateOnly StartDate,
    Guid? TechnicianId,
    IReadOnlyList<string>? Checklist,
    bool IsActive);

public sealed record PreventiveOccurrenceDto(
    Guid Id,
    Guid PlanId,
    string PlanTitle,
    string? PlanDescription,
    MaintenanceCategory Category,
    PreventiveFrequency Frequency,
    int Interval,
    Guid BuildingId,
    string BuildingCode,
    string BuildingName,
    Guid? RoomId,
    string? RoomNumber,
    string? AssetTag,
    DateTimeOffset DueAt,
    PreventiveOccurrenceStatus Status,
    bool IsOverdue,
    Guid? TechnicianId,
    string? TechnicianName,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? CompletedBy,
    string? Notes,
    IReadOnlyList<PreventiveChecklistItemDto> Checklist,
    Guid? MaintenanceRequestId,
    string? MaintenanceRequestNumber,
    /// <summary>The plan's next due time after this occurrence (set once it is completed or skipped).</summary>
    DateTimeOffset? NextDueAt);

public sealed record PreventiveOccurrenceListItemDto(
    Guid Id,
    Guid PlanId,
    string PlanTitle,
    string BuildingCode,
    string? RoomNumber,
    string? AssetTag,
    MaintenanceCategory Category,
    DateTimeOffset DueAt,
    PreventiveOccurrenceStatus Status,
    bool IsOverdue,
    string? TechnicianName,
    int ChecklistDone,
    int ChecklistTotal);

/// <summary>Completing records the ticked checklist and notes; unticked items are kept as not done.</summary>
public sealed record CompletePreventiveOccurrenceRequest(
    string? Notes,
    IReadOnlyList<PreventiveChecklistItemDto>? Checklist);

public sealed record SkipPreventiveOccurrenceRequest(string? Reason);

/// <summary>Opens a corrective request from a visit (e.g. a defect found during the inspection) and links it to the occurrence.</summary>
public sealed record RaiseRequestFromOccurrenceRequest(
    MaintenancePriority Priority,
    string Description,
    bool AffectsBedAvailability,
    /// <summary>Narrows a building-level plan to one room; must belong to the plan's building (and room, when the plan has one).</summary>
    Guid? RoomId,
    Guid? BedId,
    IReadOnlyList<Guid>? AttachmentIds);

public sealed class PreventiveOccurrenceFilter
{
    public bool AssignedToMe { get; set; }
    public string? BuildingCode { get; set; }
    public PreventiveOccurrenceStatus? Status { get; set; }
    public DateOnly? DueFrom { get; set; }
    public DateOnly? DueTo { get; set; }
    public bool? Overdue { get; set; }
    /// <summary>true = Scheduled and InProgress only; false = Completed and Skipped only; null = everything.</summary>
    public bool? Open { get; set; }
    public Guid? PlanId { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (AssignedToMe) parts.Add("assignedToMe=true");
        if (!string.IsNullOrWhiteSpace(BuildingCode)) parts.Add($"buildingCode={Uri.EscapeDataString(BuildingCode)}");
        if (Status is not null) parts.Add($"status={Status}");
        if (Open is not null) parts.Add($"open={Open.Value.ToString().ToLowerInvariant()}");
        if (DueFrom is not null) parts.Add($"dueFrom={DueFrom:yyyy-MM-dd}");
        if (DueTo is not null) parts.Add($"dueTo={DueTo:yyyy-MM-dd}");
        if (Overdue is not null) parts.Add($"overdue={Overdue.Value.ToString().ToLowerInvariant()}");
        if (PlanId is not null) parts.Add($"planId={PlanId}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}

public sealed class PreventivePlanFilter
{
    public string? BuildingCode { get; set; }
    public MaintenanceCategory? Category { get; set; }
    public bool IncludeInactive { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(BuildingCode)) parts.Add($"buildingCode={Uri.EscapeDataString(BuildingCode)}");
        if (Category is not null) parts.Add($"category={Category}");
        if (IncludeInactive) parts.Add("includeInactive=true");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}
