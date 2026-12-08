namespace Accommodation.Contracts.Notifications;

/// <summary>What happened. Clients use it for the icon and for grouping; the text is composed by the API.</summary>
public enum NotificationType
{
    RequestAssigned,
    RequestOverdue,
    MovementApprovalRequested,
    MovementDecided,
    ReservationExpiring,
    ReservationExpired,
    ContractExpiring,
    ContractExpired,
    PreventiveVisitOverdue,
    ReportDelivered,
    IdentityExpiring,
    System
}

/// <summary>Whether the e-mail copy of a notification was wanted and what happened to it.</summary>
public enum NotificationEmailStatus
{
    NotRequested,
    Pending,
    Sent,
    Failed
}

public sealed record NotificationDto(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    string? Link,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt,
    NotificationEmailStatus EmailStatus);

public sealed record UnreadCountDto(int Unread);

/// <summary>The signed-in user's own switches (today: whether notifications are also e-mailed).</summary>
public sealed record MyPreferencesDto(bool EmailNotifications);

public sealed record UpdateMyPreferencesRequest(bool EmailNotifications);

public enum ScheduleFrequency
{
    Daily,
    Weekly,
    Monthly
}

/// <summary>A report that is rendered and e-mailed on a schedule. Times are in the server's local time zone.</summary>
public sealed record ReportScheduleDto(
    Guid Id,
    string ReportName,
    string Title,
    IReadOnlyDictionary<string, string> Parameters,
    string Format,
    IReadOnlyList<string> Recipients,
    ScheduleFrequency Frequency,
    DayOfWeek? DayOfWeek,
    int? DayOfMonth,
    TimeOnly TimeOfDay,
    bool IsActive,
    DateTimeOffset? NextRunAt,
    DateTimeOffset? LastRunAt,
    string? LastResult,
    bool LastRunSucceeded,
    string CreatedByName,
    DateTimeOffset CreatedAt);

public sealed record SaveReportScheduleRequest(
    string ReportName,
    string Title,
    IReadOnlyDictionary<string, string>? Parameters,
    string Format,
    IReadOnlyList<string> Recipients,
    ScheduleFrequency Frequency,
    DayOfWeek? DayOfWeek,
    int? DayOfMonth,
    TimeOnly TimeOfDay,
    bool IsActive = true);
