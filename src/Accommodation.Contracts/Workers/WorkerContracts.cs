using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Workers;

/// <summary>NationalId is masked ("******1234") unless the caller holds Workers.ViewSensitive.</summary>
public sealed record WorkerDto(
    Guid Id,
    string EmployeeNumber,
    string FullName,
    string? Nationality,
    string NationalId,
    bool NationalIdMasked,
    string? Phone,
    Guid EmployerId,
    string EmployerName,
    Guid? BedId,
    string? BedCode,
    string? RoomNumber,
    string? BuildingCode,
    DateTimeOffset? CheckedInAt,
    DateOnly? ExpectedCheckOut,
    DateOnly? NationalIdExpiry = null,
    string? Category = null,
    WorkShift? Shift = null,
    /// <summary>The Arabic name; EmployerName comes already resolved for the request culture.</summary>
    string? FullNameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(FullName, FullNameAr);
}
