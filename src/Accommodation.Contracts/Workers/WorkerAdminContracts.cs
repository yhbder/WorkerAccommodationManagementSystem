namespace Accommodation.Contracts.Workers;

public sealed record EmployerDto(
    Guid Id,
    string Code,
    string Name,
    int ContractedBeds,
    DateOnly? ContractStart,
    DateOnly? ContractEnd,
    int ActiveWorkers);

/// <summary>Create or update a worker's master data. NationalId is stored as sent; the API masks it on the way out.</summary>
public sealed record SaveWorkerRequest(
    Guid EmployerId,
    string EmployeeNumber,
    string FullName,
    string? Nationality,
    string NationalId,
    string? Phone,
    DateOnly? ExpectedCheckOut);

/// <summary>BedId = null releases the worker's current bed (check-out); otherwise the worker moves to that bed.</summary>
public sealed record AssignBedRequest(Guid? BedId);
