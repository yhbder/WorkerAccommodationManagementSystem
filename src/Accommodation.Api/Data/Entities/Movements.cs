using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Settings;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// An employer's accommodation contract, by beds, by a number of rooms or by specific rooms (<see cref="Unit"/>).
/// The employer row keeps a cached summary (ContractedBeds, ContractStart, ContractEnd) of its contracts in force,
/// refreshed on every contract save and daily by the scheduler, so the dashboard and the employer list keep reading
/// one place.
/// </summary>
public sealed class EmployerContract : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid EmployerId { get; set; }
    public Employer Employer { get; set; } = null!;
    public string Number { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public ContractUnit Unit { get; set; } = ContractUnit.Beds;
    /// <summary>
    /// Beds the contract gives, whatever its unit: typed for Beds, ContractedRooms × BedsPerRoom for Rooms, the beds
    /// in <see cref="Rooms"/> for SpecificRooms (recomputed on save and in the daily pass). Every capacity figure sums
    /// this column.
    /// </summary>
    public int ContractedBeds { get; set; }
    /// <summary>Rooms contracted: typed for Rooms, the count of <see cref="Rooms"/> for SpecificRooms, 0 for Beds.</summary>
    public int ContractedRooms { get; set; }
    /// <summary>Beds per room of a contract by number of rooms; null for the other units.</summary>
    public int? BedsPerRoom { get; set; }
    /// <summary>False once terminated; expiry is derived from the dates and never stored.</summary>
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    /// <summary>Buildings the contracted beds are allocated in (informational; occupancy is counted estate-wide per employer).</summary>
    public List<ContractBuilding> Buildings { get; set; } = [];
    /// <summary>The rooms of a contract by specific rooms: the employer's alone while the contract is in force.</summary>
    public List<ContractRoom> Rooms { get; set; } = [];

    public bool InForceOn(DateOnly day) => IsActive && StartDate <= day && EndDate >= day;
}

public sealed class ContractRoom
{
    public Guid ContractId { get; set; }
    public EmployerContract Contract { get; set; } = null!;
    public Guid RoomId { get; set; }
    public Room Room { get; set; } = null!;
}

public sealed class ContractBuilding
{
    public Guid ContractId { get; set; }
    public EmployerContract Contract { get; set; } = null!;
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
}

/// <summary>
/// One accommodation movement (reservation, check-in, transfer, check-out, move-out) with its request, approval
/// and execution trail. Rows are never deleted: a wrong movement is corrected by a new one.
/// </summary>
public sealed class Movement : AuditableEntity
{
    public Guid Id { get; set; }
    /// <summary>MV-yyyy-nnnn.</summary>
    public string Number { get; set; } = "";
    public MovementType Type { get; set; }
    public MovementStatus Status { get; set; } = MovementStatus.Requested;
    public Guid WorkerId { get; set; }
    public Worker Worker { get; set; } = null!;
    public Guid? FromBedId { get; set; }
    public Bed? FromBed { get; set; }
    /// <summary>"B1 / 105 / A" at the time of the movement.</summary>
    public string? FromLocation { get; set; }
    public Guid? ToBedId { get; set; }
    public Bed? ToBed { get; set; }
    public string? ToLocation { get; set; }
    public string? Reason { get; set; }
    public bool OverContract { get; set; }
    public string? ExceptionReason { get; set; }
    public bool RequiresApproval { get; set; }
    public Guid RequestedByUserId { get; set; }
    public string RequestedByName { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public DateTimeOffset? ExecutedAt { get; set; }
    public Guid? ExecutedByUserId { get; set; }
    public string? ExecutedByName { get; set; }
    public DateTimeOffset? ReservedUntil { get; set; }
    public bool KeyHandedOver { get; set; }
    public bool CardHandedOver { get; set; }
    public bool? InspectionPassed { get; set; }
    public string? InspectionNotes { get; set; }
    public Guid? BatchId { get; set; }

    public bool IsOpen => Status is MovementStatus.Requested or MovementStatus.Approved;
}

/// <summary>Company-wide settings: a single row with Id = 1, created on first read.</summary>
public sealed class SystemSettings : AuditableEntity
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public bool ApproveReservations { get; set; }
    public bool ApproveCheckIns { get; set; }
    public bool ApproveTransfers { get; set; }
    public bool ApproveCheckOuts { get; set; }
    public bool ApproveMoveOuts { get; set; }
    public int ReservationExpiryHours { get; set; } = 48;
    public OverContractPolicy OverContractPolicy { get; set; } = OverContractPolicy.Warn;
    public int ContractExpiryWarningDays { get; set; } = 60;
    /// <summary>Workers whose national ID / Iqama expires within this many days are flagged and notified.</summary>
    public int NationalIdExpiryWarningDays { get; set; } = 30;
    /// <summary>Manual until the vendor platform and licence are confirmed; then Api with the base URL below.</summary>
    public Accommodation.Contracts.AccessControl.AccessControlMode AccessControlMode { get; set; } = Accommodation.Contracts.AccessControl.AccessControlMode.Manual;
    public string? AccessControlBaseUrl { get; set; }
    /// <summary>Google Maps browser key for the address card (Places search, map pin, geocoding); entered by an administrator under Settings. Null: use the server configuration, if any.</summary>
    public string? GoogleMapsApiKey { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }

    public bool RequiresApproval(MovementType type) => type switch
    {
        MovementType.Reservation => ApproveReservations,
        MovementType.CheckIn => ApproveCheckIns,
        MovementType.Transfer => ApproveTransfers,
        MovementType.CheckOut => ApproveCheckOuts,
        MovementType.MoveOut => ApproveMoveOuts,
        _ => false
    };
}
