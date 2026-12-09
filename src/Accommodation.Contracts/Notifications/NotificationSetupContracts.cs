namespace Accommodation.Contracts.Notifications;

/// <summary>Delivery channels. In-app and e-mail work today; push and SMS are listed so the setup screen can show them as not available yet.</summary>
public enum NotificationChannel
{
    InApp,
    Email,
    Push,
    Sms
}

/// <summary>
/// One event of the notification catalogue with its configuration (Setup › Notifications). The catalogue itself is
/// fixed in code (an event exists only where the API raises it); everything else is edited by administrators and
/// seeded with defaults so the system notifies out of the box.
/// </summary>
public sealed record NotificationEventDto(
    string Key,
    /// <summary>Maintenance, Preventive, Movements, Contracts, Workers, Inventory or Accounts.</summary>
    string Category,
    NotificationType Type,
    /// <summary>Placeholder names the templates may use, e.g. WorkerName, Building, DueDate (written as {WorkerName}).</summary>
    IReadOnlyList<string> Placeholders,
    /// <summary>The permission whose holders count as "managers of the affected building" for this event.</summary>
    string? ManagerPermission,
    bool SupportsLeadDays,
    bool SupportsBuildingManagers,
    bool SupportsTechnician,
    bool SupportsRequester,
    bool Enabled,
    bool InApp,
    bool Email,
    IReadOnlyList<string> Roles,
    IReadOnlyList<Guid> UserIds,
    bool ToBuildingManagers,
    bool ToAssignedTechnician,
    bool ToRequester,
    /// <summary>For "approaching" events: how many days ahead the daily check looks.</summary>
    int? LeadDays,
    /// <summary>Users may mute an optional event under My notifications; a mandatory one always reaches them.</summary>
    bool Optional,
    string SubjectEn,
    string? SubjectAr,
    string BodyEn,
    string? BodyAr,
    string DefaultSubjectEn,
    string? DefaultSubjectAr,
    string DefaultBodyEn,
    string? DefaultBodyAr,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy);

public sealed record SaveNotificationEventRequest(
    bool Enabled,
    bool InApp,
    bool Email,
    IReadOnlyList<string>? Roles,
    IReadOnlyList<Guid>? UserIds,
    bool ToBuildingManagers,
    bool ToAssignedTechnician,
    bool ToRequester,
    int? LeadDays,
    bool Optional,
    string SubjectEn,
    string? SubjectAr,
    string BodyEn,
    string? BodyAr);

/// <summary>Templates rendered with sample values, in both languages, so the editor shows what recipients will read.</summary>
public sealed record NotificationPreviewRequest(string SubjectEn, string? SubjectAr, string BodyEn, string? BodyAr);

public sealed record NotificationPreviewDto(string SubjectEn, string BodyEn, string SubjectAr, string BodyAr, IReadOnlyList<string> UnknownPlaceholders);

/// <summary>One event as the signed-in user sees it under My notifications.</summary>
public sealed record MyNotificationPreferenceDto(
    string EventKey,
    string Category,
    /// <summary>False: the administrator made the event mandatory; the switches are shown but locked.</summary>
    bool Optional,
    /// <summary>Which channels the administrator enabled for the event (a user cannot switch on what is off).</summary>
    bool InAppAvailable,
    bool EmailAvailable,
    bool InApp,
    bool Email);

public sealed record MyNotificationPreferencesDto(
    bool EmailNotifications,
    /// <summary>"en" or "ar": the language notifications and e-mails are written in for this user; null = English.</summary>
    string? PreferredLanguage,
    string? Email,
    IReadOnlyList<MyNotificationPreferenceDto> Events);

public sealed record MyNotificationPreferenceItem(string EventKey, bool InApp, bool Email);

public sealed record UpdateMyNotificationPreferencesRequest(bool EmailNotifications, string? PreferredLanguage, IReadOnlyList<MyNotificationPreferenceItem>? Events);
