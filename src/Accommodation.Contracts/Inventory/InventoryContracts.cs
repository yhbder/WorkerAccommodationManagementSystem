namespace Accommodation.Contracts.Inventory;

public sealed record SiteDto(Guid Id, string Code, string Name);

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
    int OutOfServiceBeds);

public sealed record FloorDto(Guid Id, Guid BuildingId, int Number, string Name, int TotalRooms, int TotalBeds, int OccupiedBeds);

public sealed record RoomDto(
    Guid Id,
    Guid FloorId,
    Guid BuildingId,
    string Number,
    RoomType Type,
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
    string? EmployerName);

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
