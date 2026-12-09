using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Workers;

public sealed record EmployerDto(
    Guid Id,
    string Code,
    string Name,
    int ContractedBeds,
    DateOnly? ContractStart,
    DateOnly? ContractEnd,
    int ActiveWorkers,
    string? ContactName = null,
    string? ContactPhone = null,
    string? ContactEmail = null,
    /// <summary>The employer's own address (head office); omitted by older servers.</summary>
    AddressDto? Address = null,
    /// <summary>The employer's contact people, the primary one flagged; omitted by older servers.</summary>
    IReadOnlyList<Accommodation.Contracts.Employers.EmployerContactDto>? Contacts = null,
    /// <summary>The Arabic name; omitted by older servers.</summary>
    string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);

    /// <summary>The contact flagged primary; the legacy ContactName/Phone/Email columns mirror it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Accommodation.Contracts.Employers.EmployerContactDto? PrimaryContact => Contacts?.FirstOrDefault(c => c.IsPrimary);
}

/// <summary>Create or update a worker's master data. NationalId is stored as sent; the API masks it on the way out.</summary>
public sealed record SaveWorkerRequest(
    Guid EmployerId,
    string EmployeeNumber,
    string FullName,
    string? Nationality,
    string NationalId,
    string? Phone,
    DateOnly? ExpectedCheckOut,
    DateOnly? NationalIdExpiry = null,
    string? Category = null,
    WorkShift? Shift = null,
    string? FullNameAr = null);

/// <summary>BedId = null releases the worker's current bed (check-out); otherwise the worker moves to that bed.</summary>
public sealed record AssignBedRequest(Guid? BedId);

/// <summary>A scanned document of a worker (ID, Iqama, contract…); listed and served only to holders of Workers.ViewSensitive.</summary>
public sealed record WorkerDocumentDto(Guid Id, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAt, string? UploadedBy);

public sealed record UploadWorkerDocumentRequest(string Base64Content, string ContentType, string FileName);
