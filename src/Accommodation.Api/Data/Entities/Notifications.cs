using Accommodation.Contracts.Notifications;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// One in-app notification for one user. The e-mail copy is queued here too (EmailStatus Pending) and sent by
/// the dispatcher with retries. DedupeKey stops a sweep from notifying the same condition twice.
/// </summary>
public sealed class Notification : AuditableEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public NotificationType Type { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>Relative path in the office app, e.g. /maintenance/{id}.</summary>
    public string? Link { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public NotificationEmailStatus EmailStatus { get; set; }
    public int EmailAttempts { get; set; }
    public DateTimeOffset? NextEmailAttemptAt { get; set; }
    public DateTimeOffset? EmailSentAt { get; set; }
    public string? EmailError { get; set; }
    public string? DedupeKey { get; set; }
    /// <summary>Message code and JSON argument list the office app localises; Title/Body keep the English text for e-mails and old clients.</summary>
    public string? Code { get; set; }
    public string? Args { get; set; }
}

/// <summary>A saved report run that is rendered and e-mailed on a schedule by the dispatcher.</summary>
public sealed class ReportSchedule : AuditableEntity
{
    public Guid Id { get; set; }
    public string ReportName { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The report's query parameters as a JSON object of strings.</summary>
    public string ParametersJson { get; set; } = "{}";
    public string Format { get; set; } = "pdf";
    /// <summary>Recipient addresses separated by semicolons.</summary>
    public string Recipients { get; set; } = "";
    public ScheduleFrequency Frequency { get; set; }
    public DayOfWeek? DayOfWeek { get; set; }
    public int? DayOfMonth { get; set; }
    public TimeOnly TimeOfDay { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastResult { get; set; }
    public bool LastRunSucceeded { get; set; }
    /// <summary>The report runs with this user's permissions and building scope.</summary>
    public Guid CreatedByUserId { get; set; }
    public AppUser CreatedBy { get; set; } = null!;
    public string CreatedByName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
