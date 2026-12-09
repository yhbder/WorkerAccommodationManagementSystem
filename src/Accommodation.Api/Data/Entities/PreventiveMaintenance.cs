using Accommodation.Contracts;
using Accommodation.Contracts.Maintenance;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// A recurring inspection or service (filter cleaning, tank check, panel inspection) for a building,
/// optionally narrowed to one room or a tagged asset. The scheduler keeps exactly one open occurrence
/// per active plan and <see cref="NextDueAt"/> equal to its due time.
/// </summary>
public sealed class PreventivePlan : AuditableEntity
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Category { get; set; } = MaintenanceCategory.Other;
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
    public Guid? RoomId { get; set; }
    public Room? Room { get; set; }
    /// <summary>Free-text asset reference (tag / serial) when the plan targets one piece of equipment.</summary>
    public string? AssetTag { get; set; }
    public PreventiveFrequency Frequency { get; set; } = PreventiveFrequency.Monthly;
    /// <summary>Multiplier of the frequency: Weekly × 2 = every second week.</summary>
    public int Interval { get; set; } = 1;
    public DateOnly StartDate { get; set; }
    public DateTimeOffset? NextDueAt { get; set; }
    public Guid? TechnicianId { get; set; }
    public AppUser? Technician { get; set; }
    /// <summary>Checklist template copied onto every new occurrence (stored as JSON).</summary>
    public List<string> Checklist { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public List<PreventiveOccurrence> Occurrences { get; set; } = [];
}

public sealed class PreventiveOccurrence : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public PreventivePlan Plan { get; set; } = null!;
    public DateTimeOffset DueAt { get; set; }
    public PreventiveOccurrenceStatus Status { get; set; } = PreventiveOccurrenceStatus.Scheduled;
    public Guid? TechnicianId { get; set; }
    public AppUser? Technician { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedByUserId { get; set; }
    public string? CompletedByName { get; set; }
    public string? Notes { get; set; }
    /// <summary>Checklist snapshot with tick marks (stored as JSON).</summary>
    public List<PreventiveChecklistItemDto> Checklist { get; set; } = [];
    /// <summary>Corrective request raised from this visit, if any.</summary>
    public Guid? MaintenanceRequestId { get; set; }
    public MaintenanceRequest? MaintenanceRequest { get; set; }

    public bool IsOpen => Status is PreventiveOccurrenceStatus.Scheduled or PreventiveOccurrenceStatus.InProgress;
}
