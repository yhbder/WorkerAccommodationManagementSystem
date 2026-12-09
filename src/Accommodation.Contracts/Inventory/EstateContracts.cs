using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Inventory;

// Estate setup: the Site → Building → Floor → Room → Bed hierarchy managed from the office, plus bed recommendations.

public sealed record SiteDetailDto(Guid Id, string Code, string Name, string? City, int Buildings, int Beds);

public sealed record SaveSiteRequest(string Code, string Name, string? City);

/// <summary>Address null leaves the stored address unchanged; an empty <see cref="AddressDto"/> clears it.</summary>
public sealed record SaveBuildingRequest(Guid SiteId, string Code, string Name, bool IsActive = true, AddressDto? Address = null);

public sealed record SaveFloorRequest(int Number, string? Name);

/// <summary>Type is a room-type code from Setup › Room types (built-in codes in <see cref="RoomType"/>).</summary>
public sealed record SaveRoomRequest(Guid FloorId, string Number, string Type, int Capacity);

/// <summary>Creates or edits one bed. Status is limited to Available, UnderMaintenance and OutOfService; occupancy comes from movements.</summary>
public sealed record SaveBedRequest(string Code, BedStatus Status = BedStatus.Available);

/// <summary>
/// Adds beds in bulk. With RoomId the beds go into that room; with FloorId into every room of the floor; with
/// neither, into every room of the building. Codes continue the room's existing pattern (A, B, C… or 1, 2, 3…)
/// up to <see cref="Count"/> per room, never past the room's capacity (or up to the capacity when Count is null).
/// </summary>
public sealed record BulkBedsRequest(Guid? FloorId, Guid? RoomId, int? Count, bool NumericCodes = false);

public sealed record BulkBedsResult(int RoomsTouched, int BedsCreated, IReadOnlyList<string> Skipped);

/// <summary>
/// Why a bed was ranked where it is. Code is one of ReservedForWorker, SameEmployer, OtherEmployer, SameCategory,
/// SameShift, OtherShift, PartlyFilled, EmptyRoom, SupervisorRoom, IsolationRoom; Count and Text carry the numbers and
/// names the client puts into its localized sentence.
/// </summary>
public sealed record BedReasonDto(string Code, int Count = 0, string? Text = null);

/// <summary>A free bed ranked for a worker, with the reasons it was ranked there.</summary>
public sealed record BedRecommendationDto(
    Guid BedId,
    Guid RoomId,
    Guid BuildingId,
    string BuildingCode,
    string RoomNumber,
    string BedCode,
    string RoomType,
    int Score,
    IReadOnlyList<BedReasonDto> Reasons,
    int RoomOccupied,
    int RoomCapacity,
    int SameEmployerInRoom,
    int SameCategoryInRoom,
    int SameShiftInRoom);

/// <summary>A building as the estate page sees it: the inventory figures plus whether it is active.</summary>
public sealed record EstateBuildingDto(BuildingDto Building, bool IsActive);
