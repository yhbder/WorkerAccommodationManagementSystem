using Accommodation.Contracts;

namespace Accommodation.Api.Data.Entities;

public sealed class Site : AuditableEntity
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public List<Building> Buildings { get; set; } = [];
}

public sealed class Building : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid SiteId { get; set; }
    public Site Site { get; set; } = null!;
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<Floor> Floors { get; set; } = [];
    public List<Room> Rooms { get; set; } = [];
}

public sealed class Floor : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public List<Room> Rooms { get; set; } = [];
}

public sealed class Room : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid FloorId { get; set; }
    public Floor Floor { get; set; } = null!;
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
    public string Number { get; set; } = "";
    public RoomType Type { get; set; } = RoomType.Standard;
    public int Capacity { get; set; }
    /// <summary>Opaque token printed as a QR code on the door; resolved by GET api/rooms/by-qr/{token}.</summary>
    public string QrToken { get; set; } = "";
    public List<Bed> Beds { get; set; } = [];
}

public sealed class Bed : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid RoomId { get; set; }
    public Room Room { get; set; } = null!;
    public string Code { get; set; } = "";
    public BedStatus Status { get; set; } = BedStatus.Available;
    public Guid? WorkerId { get; set; }
    public Worker? Worker { get; set; }
    public DateTimeOffset? StatusChangedAt { get; set; }
    /// <summary>Set while the bed is Reserved for a specific worker (a Reservation movement); null for a bed reserved generically.</summary>
    public Guid? ReservedForWorkerId { get; set; }
    public Worker? ReservedForWorker { get; set; }
    /// <summary>When the reservation lapses; the scheduler frees the bed after this time.</summary>
    public DateTimeOffset? ReservedUntil { get; set; }
}

public sealed class Employer : AuditableEntity
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Beds the employer has contracted for; the contractual gap is contracted − occupied.</summary>
    public int ContractedBeds { get; set; }
    public DateOnly? ContractStart { get; set; }
    public DateOnly? ContractEnd { get; set; }
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    public List<Worker> Workers { get; set; } = [];
}

public sealed class Worker : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid EmployerId { get; set; }
    public Employer Employer { get; set; } = null!;
    public string EmployeeNumber { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Nationality { get; set; }
    /// <summary>National ID / Iqama. Returned masked unless the caller holds Workers.ViewSensitive.</summary>
    public string NationalId { get; set; } = "";
    public string? Phone { get; set; }
    public DateTimeOffset? CheckedInAt { get; set; }
    public DateOnly? ExpectedCheckOut { get; set; }
    /// <summary>Expiry of the national ID / Iqama; the sweep warns before it and flags it once passed.</summary>
    public DateOnly? NationalIdExpiry { get; set; }
    public WorkerCategory? Category { get; set; }
    public WorkShift? Shift { get; set; }
    public bool IsActive { get; set; } = true;
}
