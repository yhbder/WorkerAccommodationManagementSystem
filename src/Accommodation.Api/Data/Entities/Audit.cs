namespace Accommodation.Api.Data.Entities;

/// <summary>
/// Creation / modification stamps on every business row. Filled by <see cref="Infrastructure.AuditInterceptor"/>
/// from the signed-in user on SaveChanges; null user id means a system action (seeder, scheduler).
/// </summary>
public abstract class AuditableEntity
{
    public DateTime CreatedOnUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public Guid? ModifiedByUserId { get; set; }
}

/// <summary>
/// One line of the audit trail: who did what to which row, with the changed values as JSON.
/// Written by the interceptor for entity changes made inside an HTTP request and by <see cref="Infrastructure.AuditLog"/>
/// for semantic events (sign-in, role changes, ...). Append-only; never updated or deleted by the application.
/// </summary>
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime OccurredOnUtc { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorName { get; set; }
    /// <summary>Created / Modified / Deleted for row changes, or an event name such as Login, LoginFailed, RolesChanged.</summary>
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    /// <summary>The user the entry is about (the user row itself, the account that signed in, ...), for per-user history.</summary>
    public Guid? TargetUserId { get; set; }
    /// <summary>JSON: {"Property": {"old": .., "new": ..}} for row changes, or event details.</summary>
    public string? Changes { get; set; }
    public string? IpAddress { get; set; }
    public string? RequestPath { get; set; }
}
