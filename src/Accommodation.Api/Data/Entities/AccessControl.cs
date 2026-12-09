using Accommodation.Contracts.AccessControl;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// A credential group in the access-control platform: one per building (the doors of that building) plus any
/// restricted areas. Biometric enrolment stays in the platform; this side only knows the group's code and id.
/// </summary>
public sealed class AccessGroup : AuditableEntity
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    /// <summary>Null for an estate-wide group (e.g. a restricted area shared by every building).</summary>
    public Guid? BuildingId { get; set; }
    public Building? Building { get; set; }
    public bool IsRestricted { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>The platform's own identifier for the group, when it differs from the code.</summary>
    public string? ExternalId { get; set; }
}

/// <summary>
/// One grant or revoke the platform has to apply. Written in the same transaction as the movement that caused it,
/// sent by the dispatcher with retries (the command id is the idempotency reference), or worked by hand from the
/// daily report when there is no API.
/// </summary>
public sealed class AccessCommand : AuditableEntity
{
    public Guid Id { get; set; }
    public AccessCommandType Type { get; set; }
    public AccessCommandStatus Status { get; set; } = AccessCommandStatus.Pending;
    public AccessCommandTrigger Trigger { get; set; }
    public Guid WorkerId { get; set; }
    public Worker Worker { get; set; } = null!;
    public Guid AccessGroupId { get; set; }
    public AccessGroup AccessGroup { get; set; } = null!;
    public Guid? MovementId { get; set; }
    public Movement? Movement { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public string? ExternalReference { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedByUserId { get; set; }
    public string? CompletedByName { get; set; }
    public string? CompletionNote { get; set; }
    /// <summary>Stops a sweep from queuing the same command twice (e.g. one revoke per worker per expired contract).</summary>
    public string? DedupeKey { get; set; }

    public bool IsOpen => Status is AccessCommandStatus.Pending or AccessCommandStatus.Failed;
}
