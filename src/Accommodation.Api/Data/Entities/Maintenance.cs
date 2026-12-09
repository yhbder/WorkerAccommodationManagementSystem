using Accommodation.Contracts;

namespace Accommodation.Api.Data.Entities;

public sealed class MaintenanceRequest : AuditableEntity
{
    public Guid Id { get; set; }
    public string Number { get; set; } = "";
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
    public Guid? RoomId { get; set; }
    public Room? Room { get; set; }
    public Guid? BedId { get; set; }
    public Bed? Bed { get; set; }
    /// <summary>A code from Setup › Maintenance request categories (built-in codes in <see cref="MaintenanceCategory"/>).</summary>
    public string Category { get; set; } = MaintenanceCategory.Other;
    public MaintenancePriority Priority { get; set; }
    public MaintenanceStatus Status { get; set; } = MaintenanceStatus.New;
    public string Description { get; set; } = "";
    public Guid? ReportedByUserId { get; set; }
    public string? ReportedByName { get; set; }
    public DateTimeOffset ReportedAt { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public Guid? TechnicianId { get; set; }
    public AppUser? Technician { get; set; }
    public decimal? Cost { get; set; }
    public Guid? AssetId { get; set; }
    public Asset? Asset { get; set; }
    public bool AffectsBedAvailability { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public List<MaintenanceEvent> Events { get; set; } = [];

    public bool IsOpen => Status is not (MaintenanceStatus.Completed or MaintenanceStatus.Cancelled);
}

public sealed class MaintenanceEvent : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid RequestId { get; set; }
    public MaintenanceRequest Request { get; set; } = null!;
    public DateTimeOffset At { get; set; }
    public Guid? ByUserId { get; set; }
    public string ByName { get; set; } = "";
    public MaintenanceStatus? Status { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Message code and JSON argument list the office app localises; null for a free-text note. Text keeps the English form.</summary>
    public string? Code { get; set; }
    public string? Args { get; set; }
}

/// <summary>
/// Uploaded file (photo). Uploaded first with an entity type, then linked to a maintenance
/// request / inventory report when that record is created (EntityId set).
/// </summary>
public sealed class Attachment : AuditableEntity
{
    public Guid Id { get; set; }
    public string EntityType { get; set; } = "";
    public Guid? EntityId { get; set; }
    public string FileName { get; set; } = "";
    /// <summary>Path relative to the attachments root, e.g. 2026/12/{id}.jpg.</summary>
    public string RelativePath { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public Guid? UploadedByUserId { get; set; }
}
