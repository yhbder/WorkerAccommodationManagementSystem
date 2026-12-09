using Accommodation.Contracts.Settings;

namespace Accommodation.Contracts.Movements;

/// <summary>The accommodation movements of the proposal: allocation, temporary reservation, check-in, transfer, check-out and move-out.</summary>
public enum MovementType
{
    /// <summary>Holds a bed for a worker who has not arrived yet; expires automatically.</summary>
    Reservation,
    CheckIn,
    /// <summary>One transaction: the old bed becomes available, the new one occupied, both stay in the worker's history.</summary>
    Transfer,
    /// <summary>Releases the bed; the worker stays registered and can check in again.</summary>
    CheckOut,
    /// <summary>Check-out plus deactivation: the worker leaves the accommodation for good.</summary>
    MoveOut
}

public enum MovementStatus
{
    /// <summary>Waiting for an approver (someone other than the requester).</summary>
    Requested,
    Approved,
    Rejected,
    /// <summary>Applied to the beds. For a reservation this means the bed is held.</summary>
    Executed,
    Cancelled,
    /// <summary>A reservation whose hold time ran out before the worker checked in.</summary>
    Expired
}

/// <summary>One movement with its full approval and execution trail. Locations are text snapshots ("B1 / 105 / A") so history survives later bed changes.</summary>
public sealed record MovementDto(
    Guid Id,
    string Number,
    MovementType Type,
    MovementStatus Status,
    Guid WorkerId,
    string WorkerEmployeeNumber,
    string WorkerName,
    Guid EmployerId,
    string EmployerName,
    Guid? FromBedId,
    string? FromLocation,
    string? FromBuildingCode,
    Guid? ToBedId,
    string? ToLocation,
    string? ToBuildingCode,
    string? Reason,
    /// <summary>The movement takes the employer past its contracted beds (allowed as an exception under the Warn policy).</summary>
    bool OverContract,
    string? ExceptionReason,
    bool RequiresApproval,
    Guid RequestedByUserId,
    string RequestedBy,
    DateTimeOffset RequestedAt,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    DateTimeOffset? ExecutedAt,
    string? ExecutedBy,
    DateTimeOffset? ReservedUntil,
    bool KeyHandedOver,
    bool CardHandedOver,
    bool? InspectionPassed,
    string? InspectionNotes,
    /// <summary>Set on movements created together by a bulk check-in or transfer.</summary>
    Guid? BatchId);

/// <summary>
/// Requests one movement. ToBedId is required for Reservation, CheckIn and Transfer and ignored otherwise.
/// ExceptionReason is required when the movement exceeds the employer's contracted beds.
/// </summary>
public sealed record RequestMovementRequest(
    MovementType Type,
    Guid WorkerId,
    Guid? ToBedId,
    string? Reason,
    string? ExceptionReason,
    /// <summary>Reservation only; defaults to now + the configured expiry hours.</summary>
    DateTimeOffset? ReservedUntil,
    bool KeyHandedOver = false,
    bool CardHandedOver = false,
    /// <summary>Check-out / move-out: result of the bed and room inspection.</summary>
    bool? InspectionPassed = null,
    string? InspectionNotes = null);

public sealed record BulkMovementItem(Guid WorkerId, Guid ToBedId);

/// <summary>Bulk check-in or transfer: every item is validated first; then all are executed in one transaction, or all wait for approval.</summary>
public sealed record BulkMovementRequest(
    MovementType Type,
    IReadOnlyList<BulkMovementItem> Items,
    string? Reason,
    string? ExceptionReason,
    bool KeyHandedOver = false,
    bool CardHandedOver = false);

public sealed record BulkMovementResult(Guid BatchId, IReadOnlyList<MovementDto> Movements, bool PendingApproval);

public sealed record DecideMovementRequest(string? Note);

/// <summary>Contracted vs. used beds of one employer, so a client can warn before requesting a reservation or check-in.</summary>
public sealed record EmployerCapacityDto(
    Guid EmployerId,
    string EmployerName,
    int ContractedBeds,
    int OccupiedBeds,
    int ReservedBeds,
    /// <summary>Contracted − occupied − reserved; negative when the employer is already over its contract.</summary>
    int FreeContractedBeds,
    OverContractPolicy Policy,
    /// <summary>Rooms contracted to the employer alone (contracts by specific rooms in force today); a bed in one of them is never over contract.</summary>
    IReadOnlyList<Guid> ContractedRoomIds,
    /// <summary>Beds the employer may still take outside those rooms: its bed and room-count contracts minus what it uses outside them.</summary>
    int FreeOutsideRooms);

public sealed class MovementFilter
{
    public Guid? WorkerId { get; set; }
    public string? BuildingCode { get; set; }
    public MovementType? Type { get; set; }
    public MovementStatus? Status { get; set; }
    /// <summary>true = Requested only (the approval queue); false = everything that is no longer waiting.</summary>
    public bool? Pending { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>Matches the movement number, the worker's name or employee number.</summary>
    public string? Search { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (WorkerId is not null) parts.Add($"workerId={WorkerId}");
        if (!string.IsNullOrWhiteSpace(BuildingCode)) parts.Add($"buildingCode={Uri.EscapeDataString(BuildingCode)}");
        if (Type is not null) parts.Add($"type={Type}");
        if (Status is not null) parts.Add($"status={Status}");
        if (Pending is not null) parts.Add($"pending={Pending.Value.ToString().ToLowerInvariant()}");
        if (From is not null) parts.Add($"from={From:yyyy-MM-dd}");
        if (To is not null) parts.Add($"to={To:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}
