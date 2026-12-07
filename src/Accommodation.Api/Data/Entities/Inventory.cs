using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;

namespace Accommodation.Api.Data.Entities;

public sealed class InventoryReport : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
    public Guid? RoomId { get; set; }
    public Room? Room { get; set; }
    public DateTimeOffset SnapshotAt { get; set; }
    public DateTimeOffset CountedAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public Guid CountedByUserId { get; set; }
    public string CountedByName { get; set; } = "";
    public int BedsCounted { get; set; }
    public int Discrepancies { get; set; }
    /// <summary>True once every discrepancy line has an action (or the count had none).</summary>
    public bool Resolved { get; set; }
    public string? ResolutionNote { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public string? ResolvedByName { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? Note { get; set; }
    public List<InventoryReportLine> Lines { get; set; } = [];
}

public sealed class InventoryReportLine : AuditableEntity
{
    /// <summary>Per-bed photos are linked to the line with this attachment entity type.</summary>
    public const string AttachmentEntity = "InventoryReportLine";

    public Guid Id { get; set; }
    public Guid ReportId { get; set; }
    public InventoryReport Report { get; set; } = null!;
    public Guid BedId { get; set; }
    public BedStatus ExpectedStatus { get; set; }
    public BedStatus ObservedStatus { get; set; }
    public DiscrepancyKind Discrepancy { get; set; }
    public string? ObservedWorkerEmployeeNumber { get; set; }
    public string? Note { get; set; }

    // Resolution (office): what was decided, by whom and when. Only discrepancy lines get one.
    public bool Resolved { get; set; }
    public InventoryResolutionAction? ResolutionAction { get; set; }
    public string? ResolutionNote { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public string? ResolvedByName { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    /// <summary>Corrective request opened by <see cref="InventoryResolutionAction.RaiseMaintenance"/>.</summary>
    public Guid? MaintenanceRequestId { get; set; }
    public MaintenanceRequest? MaintenanceRequest { get; set; }

    public bool IsDiscrepancy => Discrepancy != DiscrepancyKind.None;
}
