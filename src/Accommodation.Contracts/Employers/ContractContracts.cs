using Accommodation.Contracts.Common;
using Accommodation.Contracts.Workers;

namespace Accommodation.Contracts.Employers;

/// <summary>Derived from the dates and the active flag; never stored.</summary>
public enum ContractState
{
    Upcoming,
    Active,
    /// <summary>Active and ending within the configured warning window (60 days by default).</summary>
    Expiring,
    Expired,
    /// <summary>Deactivated before its end date.</summary>
    Terminated
}

/// <summary>What a contract counts. Whichever it is, the contract's ContractedBeds holds the beds it gives.</summary>
public enum ContractUnit
{
    /// <summary>A number of beds anywhere in the estate.</summary>
    Beds,
    /// <summary>A number of rooms of a stated size: ContractedRooms × BedsPerRoom beds, anywhere in the estate.</summary>
    Rooms,
    /// <summary>
    /// Named rooms. Their beds are the contracted beds, and the rooms are the employer's alone while the contract is
    /// in force: another employer's worker cannot be placed in them, and a room is in one such contract at a time.
    /// </summary>
    SpecificRooms
}

/// <summary>A room listed in a contract by specific rooms, with the beds it has today.</summary>
public sealed record ContractRoomDto(Guid RoomId, Guid BuildingId, string BuildingCode, string RoomNumber, int Beds);

/// <summary>
/// An employer's accommodation contract: the period, the beds the employer has contracted and the buildings
/// those beds are allocated in. The employer-level figures compare the beds in force today with actual use.
/// </summary>
public sealed record ContractDto(
    Guid Id,
    Guid EmployerId,
    string EmployerCode,
    string EmployerName,
    string Number,
    DateOnly StartDate,
    DateOnly EndDate,
    /// <summary>Beds the contract gives: typed for Beds, rooms × beds per room for Rooms, the beds in the listed rooms for SpecificRooms.</summary>
    int ContractedBeds,
    ContractUnit Unit,
    /// <summary>Rooms contracted; 0 for a contract by beds.</summary>
    int ContractedRooms,
    /// <summary>Beds per room of a contract by number of rooms; null otherwise.</summary>
    int? BedsPerRoom,
    bool IsActive,
    ContractState State,
    /// <summary>Days until the end date; negative once expired.</summary>
    int DaysToExpiry,
    IReadOnlyList<LookupDto> Buildings,
    /// <summary>The rooms of a contract by specific rooms; empty otherwise.</summary>
    IReadOnlyList<ContractRoomDto> Rooms,
    string? Notes,
    /// <summary>Sum of the employer's contracts in force today.</summary>
    int EmployerContractedBeds,
    int EmployerOccupiedBeds,
    int EmployerReservedBeds,
    /// <summary>Contracted − occupied, per the proposal's definition of the contractual gap.</summary>
    int ContractualGap);

/// <summary>A contract with the workers it would affect: the employer's workers who hold a bed or a reservation.</summary>
public sealed record ContractDetailDto(ContractDto Contract, IReadOnlyList<WorkerDto> HousedWorkers);

public sealed record SaveContractRequest(
    Guid EmployerId,
    string Number,
    DateOnly StartDate,
    DateOnly EndDate,
    int ContractedBeds,
    IReadOnlyList<Guid>? BuildingIds,
    string? Notes,
    bool IsActive,
    /// <summary>Beds (default: ContractedBeds), Rooms (ContractedRooms × BedsPerRoom) or SpecificRooms (RoomIds).</summary>
    ContractUnit Unit = ContractUnit.Beds,
    int ContractedRooms = 0,
    int? BedsPerRoom = null,
    IReadOnlyList<Guid>? RoomIds = null);

/// <summary>One person at an employer. Exactly one contact per employer is primary; the API clears the previous primary when another is chosen.</summary>
public sealed record EmployerContactDto(
    Guid Id,
    string FullName,
    string? JobTitle,
    string? Mobile,
    string? Email,
    AddressDto Address,
    bool IsPrimary,
    /// <summary>Name and job title in Arabic, for Arabic letters and the Arabic UI.</summary>
    string? FullNameAr = null,
    string? JobTitleAr = null,
    /// <summary>Office (landline) number.</summary>
    string? Phone = null)
{
    /// <summary>The name for the current UI language: Arabic when available under "ar", else the Latin name.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(FullNameAr) ? FullNameAr : FullName;
    [System.Text.Json.Serialization.JsonIgnore]
    public string? DisplayJobTitle => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(JobTitleAr) ? JobTitleAr : JobTitle;
}

/// <summary>A contact as the editor sends it: Id null for a new one; a contact missing from the list is removed.</summary>
public sealed record SaveEmployerContactRequest(
    Guid? Id,
    string FullName,
    string? JobTitle = null,
    string? Mobile = null,
    string? Email = null,
    AddressDto? Address = null,
    bool IsPrimary = false,
    string? FullNameAr = null,
    string? JobTitleAr = null,
    string? Phone = null);

/// <summary>
/// Creates or updates an employer. <see cref="Address"/> null leaves the stored address unchanged (an empty address clears it).
/// <see cref="Contacts"/> null leaves the contacts unchanged; a list replaces them (match by Id, add the ones without, remove
/// the rest). When the employer has contacts, the legacy ContactName/ContactPhone/ContactEmail columns follow the primary
/// contact and the three values sent here are ignored; without contacts they are stored as sent.
/// </summary>
public sealed record SaveEmployerRequest(
    string Code,
    string Name,
    string? ContactName = null,
    string? ContactPhone = null,
    string? ContactEmail = null,
    AddressDto? Address = null,
    IReadOnlyList<SaveEmployerContactRequest>? Contacts = null,
    string? NameAr = null);

public sealed class ContractFilter
{
    public Guid? EmployerId { get; set; }
    public bool IncludeInactive { get; set; }
    /// <summary>Only contracts ending within this many days (and not yet expired).</summary>
    public int? ExpiringWithinDays { get; set; }
    /// <summary>Only contracts ending within the configured warning window (Settings › Contract expiry warning days).</summary>
    public bool ExpiringOnly { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 25;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (EmployerId is not null) parts.Add($"employerId={EmployerId}");
        if (IncludeInactive) parts.Add("includeInactive=true");
        if (ExpiringWithinDays is not null) parts.Add($"expiringWithinDays={ExpiringWithinDays}");
        if (ExpiringOnly) parts.Add("expiringOnly=true");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}
