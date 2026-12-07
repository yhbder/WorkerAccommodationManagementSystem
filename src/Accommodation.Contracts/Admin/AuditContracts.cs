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

/// <summary>Query for GET api/admin/audit (the estate-wide log). Every value is optional.</summary>
public sealed class AuditFilter
{
    public string? Action { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    /// <summary>Matches the actor's name or the user id (actor or target) as text.</summary>
    public string? Search { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 50;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Action)) parts.Add($"action={Uri.EscapeDataString(Action)}");
        if (!string.IsNullOrWhiteSpace(EntityType)) parts.Add($"entityType={Uri.EscapeDataString(EntityType)}");
        if (!string.IsNullOrWhiteSpace(EntityId)) parts.Add($"entityId={Uri.EscapeDataString(EntityId)}");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        if (From is { } f) parts.Add($"from={Uri.EscapeDataString(f.ToString("O"))}");
        if (To is { } t) parts.Add($"to={Uri.EscapeDataString(t.ToString("O"))}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}
