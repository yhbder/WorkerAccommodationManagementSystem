using Accommodation.Contracts.Maintenance;

namespace Accommodation.Contracts.Public;

/// <summary>What the anonymous QR form may know about a room: enough to confirm the place, nothing about who lives there.</summary>
public sealed record PublicRoomDto(
    string BuildingCode,
    string BuildingName,
    string RoomNumber,
    string FloorName,
    IReadOnlyList<string> BedCodes);

/// <summary>A photo sent with an anonymous report (base64 in JSON, like the authenticated upload).</summary>
public sealed record PublicPhoto(string Base64Content, string ContentType, string? FileName);

/// <summary>A fault reported from the room's QR code without an account. At most three photos.</summary>
public sealed record PublicIssueRequest(
    MaintenanceCategory Category,
    string Description,
    string? ReporterName,
    string? ReporterPhone,
    /// <summary>Bed code within the room (A, B, ...) when the fault is on one bed.</summary>
    string? BedCode,
    bool AffectsBed,
    IReadOnlyList<PublicPhoto>? Photos);

/// <summary>The receipt shown to the reporter.</summary>
public sealed record PublicIssueReceiptDto(string Number, DateTimeOffset ReportedAt, string BuildingCode, string RoomNumber, int Photos);
