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
    WorkerCategory? Category = null,
    WorkShift? Shift = null);
