namespace Accommodation.Contracts.Admin;

/// <summary>
/// One audit trail line. Action is Created / Modified / Deleted for row changes (Changes holds
/// {"Property": {"old": .., "new": ..}} or the full row) or an event name such as Login, LoginFailed,
/// MfaChallenged, MfaFailed, Logout, RolesChanged, BuildingAccessChanged (Changes holds the event details).
/// </summary>
public sealed record AuditEntryDto(
    long Id,
    DateTimeOffset OccurredOnUtc,
    Guid? ActorUserId,
    string? ActorName,
    string Action,
    string EntityType,
    string? EntityId,
    Guid? TargetUserId,
    string? Changes,
    string? IpAddress);
