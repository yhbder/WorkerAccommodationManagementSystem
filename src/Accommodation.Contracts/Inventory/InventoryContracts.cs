using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Inventory;

public sealed record SiteDto(Guid Id, string Code, string Name, string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

public sealed record BuildingDto(
    Guid Id,
    string Code,
    string Name,
    Guid SiteId,
    string SiteName,
    int TotalRooms,
    int TotalBeds,
    int OccupiedBeds,
    int AvailableBeds,
    int BedsUnderMaintenance,
    int OutOfServiceBeds,
    /// <summary>Where the building is (Google formatted address, Short Address, pin); omitted by older servers.</summary>
    AddressDto? Address = null,
    /// <summary>The Arabic name; SiteName comes already resolved for the request culture.</summary>
    string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

public sealed record FloorDto(Guid Id, Guid BuildingId, int Number, string Name, int TotalRooms, int TotalBeds, int OccupiedBeds, string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

public sealed record RoomDto(
    Guid Id,
    Guid FloorId,
    Guid BuildingId,
    string Number,
    string Type,
    int Capacity,
    int OccupiedBeds,
    BedStatus Status,
    string? QrToken);

public sealed record BedDto(
    Guid Id,
    Guid RoomId,
    string Code,
    BedStatus Status,
    Guid? WorkerId,
    string? WorkerName,
    string? WorkerEmployeeNumber,
    string? EmployerName,
    /// <summary>The worker a Reserved bed is held for (null when the bed is not reserved or is reserved generically).</summary>
    string? ReservedForName = null,
    string? ReservedForEmployeeNumber = null);

/// <summary>Everything a device needs to run an offline room-by-room inventory of one building.</summary>
public sealed record BuildingSnapshotDto(
    BuildingDto Building,
    IReadOnlyList<FloorDto> Floors,
    IReadOnlyList<RoomDto> Rooms,
    IReadOnlyList<BedDto> Beds,
    DateTimeOffset SnapshotAt);

public sealed record ObservedBed(
    Guid BedId,
    BedStatus ExpectedStatus,
    BedStatus ObservedStatus,
    DiscrepancyKind Discrepancy,
    string? ObservedWorkerEmployeeNumber,
    string? Note,
    IReadOnlyList<Guid>? AttachmentIds);

/// <summary>Submitted once per room (or per building) with a client-generated idempotency key.</summary>
public sealed record SubmitInventoryRequest(
    Guid BuildingId,
    Guid? RoomId,
    DateTimeOffset SnapshotAt,
    DateTimeOffset CountedAt,
    IReadOnlyList<ObservedBed> Beds,
    string? Note);

public sealed record InventoryReportDto(
    Guid Id,
    Guid BuildingId,
    string BuildingCode,
    Guid? RoomId,
    string? RoomNumber,
    DateTimeOffset CountedAt,
    string CountedBy,
    int BedsCounted,
    int Discrepancies,
    bool Resolved,
    string? ResolutionNote);

/// <summary>What the office decided about one discrepancy line of a count.</summary>
public enum InventoryResolutionAction
{
    /// <summary>The count is right: the bed is updated to the observed state.</summary>
    Confirmed,
    /// <summary>The system was right: nothing changes.</summary>
    Dismissed,
    /// <summary>A corrective maintenance request is opened for the bed and linked to the line.</summary>
    RaiseMaintenance
}

/// <summary>One counted bed of a report with its resolution, when the office has acted on it.</summary>
public sealed record InventoryReportLineDto(
    Guid Id,
    Guid BedId,
    string RoomNumber,
    string BedCode,
    BedStatus ExpectedStatus,
    BedStatus ObservedStatus,
    DiscrepancyKind Discrepancy,
    string? ObservedWorkerEmployeeNumber,
    string? Note,
    IReadOnlyList<AttachmentDto> Photos,
    bool Resolved,
    InventoryResolutionAction? Action,
    string? ActionNote,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAt,
    Guid? MaintenanceRequestId,
    string? MaintenanceRequestNumber)
{
    public bool IsDiscrepancy => Discrepancy != DiscrepancyKind.None;
}

/// <summary>GET api/inventory/reports/{id}: the summary plus every line. The list keeps <see cref="InventoryReportDto"/>.</summary>
public sealed record InventoryReportDetailDto(
    Guid Id,
    Guid BuildingId,
    string BuildingCode,
    string BuildingName,
    Guid? RoomId,
    string? RoomNumber,
    DateTimeOffset SnapshotAt,
    DateTimeOffset CountedAt,
    string CountedBy,
    int BedsCounted,
    int Discrepancies,
    bool Resolved,
    string? ResolutionNote,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAt,
    string? Note,
    /// <summary>Photos attached to the count as a whole (older counts); per-bed photos are on the lines.</summary>
    IReadOnlyList<AttachmentDto> Photos,
    IReadOnlyList<InventoryReportLineDto> Lines);

public sealed record ResolveInventoryLineRequest(Guid LineId, InventoryResolutionAction Action, string? Note);

/// <summary>
/// POST api/inventory/reports/{id}/resolve. Lines may be resolved over several calls; the report is
/// Resolved once every discrepancy line has an action. Send Idempotency-Key so retries are safe.
/// </summary>
public sealed record ResolveInventoryReportRequest(string? ResolutionNote, IReadOnlyList<ResolveInventoryLineRequest> Lines);
