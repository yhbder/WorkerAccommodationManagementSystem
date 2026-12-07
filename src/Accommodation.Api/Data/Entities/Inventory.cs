using Accommodation.Contracts;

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
    public bool Resolved { get; set; }
    public string? ResolutionNote { get; set; }
    public string? Note { get; set; }
    public List<InventoryReportLine> Lines { get; set; } = [];
}

public sealed class InventoryReportLine : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid ReportId { get; set; }
    public InventoryReport Report { get; set; } = null!;
    public Guid BedId { get; set; }
    public BedStatus ExpectedStatus { get; set; }
    public BedStatus ObservedStatus { get; set; }
    public DiscrepancyKind Discrepancy { get; set; }
    public string? ObservedWorkerEmployeeNumber { get; set; }
    public string? Note { get; set; }
}
