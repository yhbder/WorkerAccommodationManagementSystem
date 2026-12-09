using Accommodation.Contracts;

namespace Accommodation.Api.Data.Entities;

public sealed class Site : AuditableEntity
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The Arabic name (optional); Name is the English one.</summary>
    public string? NameAr { get; set; }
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
    public string? NameAr { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Where the building is; owned, always present (fields null until the office records it).</summary>
    public Address Address { get; set; } = new();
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
    public string? NameAr { get; set; }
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
    /// <summary>A room-type code from Setup › Room types (built-in codes in <see cref="RoomType"/>).</summary>
    public string Type { get; set; } = RoomType.Standard;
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
    public string? NameAr { get; set; }
    /// <summary>Beds the employer has contracted for; the contractual gap is contracted − occupied.</summary>
    public int ContractedBeds { get; set; }
    public DateOnly? ContractStart { get; set; }
    public DateOnly? ContractEnd { get; set; }
    /// <summary>Legacy contact columns, kept for reports and the contract-expiry e-mails; mirror the primary <see cref="Contacts"/> entry when there is one.</summary>
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    /// <summary>The employer's own (head office) address.</summary>
    public Address Address { get; set; } = new();
    public List<EmployerContact> Contacts { get; set; } = [];
    public List<Worker> Workers { get; set; } = [];
}

/// <summary>
/// A person at an employer. Exactly one contact per employer is primary (a filtered unique index guarantees it);
/// the employer's legacy ContactName/Phone/Email follow the primary contact.
/// </summary>
public sealed class EmployerContact : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid EmployerId { get; set; }
    public Employer Employer { get; set; } = null!;
    public string FullName { get; set; } = "";
    /// <summary>The name in Arabic, for Arabic letters and the Arabic UI.</summary>
    public string? FullNameAr { get; set; }
    public string? JobTitle { get; set; }
    public string? JobTitleAr { get; set; }
    /// <summary>Office (landline) number, stored as typed.</summary>
    public string? Phone { get; set; }
    /// <summary>Stored as typed (Saudi mobile or international + form accepted).</summary>
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public Address Address { get; set; } = new();
    public bool IsPrimary { get; set; }
}

/// <summary>
/// Owned value object shared by buildings, employers and employer contacts: the address as Google Maps displays it,
/// the pin coordinates, the Google place id, and the Saudi National Address Short Address, which is typed by hand and
/// never derived from the map. Columns: AddressLine, ShortAddress, Latitude, Longitude, PlaceId.
/// </summary>
public sealed class Address
{
    /// <summary>The address on one line: Google's formatted address for a picked pin, otherwise the parts composed by AddressValidation.</summary>
    public string? Line { get; set; }
    /// <summary>National Address parts: building number (4 digits), street, district, city, region, country, postal code (5 digits), additional number (4 digits).</summary>
    public string? BuildingNumber { get; set; }
    public string? Street { get; set; }
    public string? District { get; set; }
    public string? City { get; set; }
    public string? Region { get; set; }
    public string? Country { get; set; }
    public string? PostalCode { get; set; }
    public string? AdditionalNumber { get; set; }
    /// <summary>4 letters + 4 digits, upper case (e.g. RRRD2929).</summary>
    public string? ShortAddress { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceId { get; set; }

    public bool IsEmpty => Line is null && ShortAddress is null && Latitude is null && Longitude is null && PlaceId is null
        && BuildingNumber is null && Street is null && District is null && City is null && Region is null && Country is null && PostalCode is null && AdditionalNumber is null;
}

public sealed class Worker : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid EmployerId { get; set; }
    public Employer Employer { get; set; } = null!;
    public string EmployeeNumber { get; set; } = "";
    public string FullName { get; set; } = "";
    /// <summary>The name in Arabic letters (optional); FullName is the English / Latin one.</summary>
    public string? FullNameAr { get; set; }
    /// <summary>A code from Setup › Nationalities.</summary>
    public string? Nationality { get; set; }
    /// <summary>National ID / Iqama. Returned masked unless the caller holds Workers.ViewSensitive.</summary>
    public string NationalId { get; set; } = "";
    public string? Phone { get; set; }
    public DateTimeOffset? CheckedInAt { get; set; }
    public DateOnly? ExpectedCheckOut { get; set; }
    /// <summary>Expiry of the national ID / Iqama; the sweep warns before it and flags it once passed.</summary>
    public DateOnly? NationalIdExpiry { get; set; }
    /// <summary>A code from Setup › Worker categories (built-in codes in <see cref="WorkerCategory"/>).</summary>
    public string? Category { get; set; }
    public WorkShift? Shift { get; set; }
    public bool IsActive { get; set; } = true;
}
