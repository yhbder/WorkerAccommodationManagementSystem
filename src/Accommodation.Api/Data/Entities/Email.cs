using Accommodation.Contracts.Settings;

namespace Accommodation.Api.Data.Entities;

/// <summary>
/// The outgoing mail account administrators configure under Setup › Email account: one row with Id = 1. The password
/// is stored protected with ASP.NET Core Data Protection (<see cref="PasswordProtected"/>) and never returned to a
/// client. When the row is missing, disabled or has no host, the server configuration (Email section) applies.
/// </summary>
public sealed class EmailAccountSettings : AuditableEntity
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public bool Enabled { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;
    public string? Username { get; set; }
    /// <summary>The SMTP password, protected by IDataProtector (purpose "EmailAccount.Password"); null when none is stored.</summary>
    public string? PasswordProtected { get; set; }
    public string? FromAddress { get; set; }
    public string? FromName { get; set; }
    public string? ReplyTo { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }

    public bool IsUsable => Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);
}

/// <summary>
/// The outbox: every outgoing e-mail is a row here first and is delivered by the dispatcher with retries and backoff,
/// so a mail server outage never blocks the action that produced the mail. Rows stay as the e-mail log.
/// </summary>
public sealed class EmailOutboxMessage
{
    public const string KindNotification = "Notification";
    public const string KindAuth = "Auth";
    public const string KindReport = "Report";
    public const string KindTest = "Test";

    public Guid Id { get; set; }
    /// <summary>Recipient addresses separated by "; ".</summary>
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string? ReplyTo { get; set; }
    public EmailMessageStatus Status { get; set; } = EmailMessageStatus.Pending;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    /// <summary>Account, Server or Pickup: which configuration delivered the message.</summary>
    public string? SentVia { get; set; }
    /// <summary>Notification, Auth, Report or Test.</summary>
    public string Kind { get; set; } = KindNotification;
    /// <summary>The recipient user when the mail goes to an account holder (notifications, sign-in codes).</summary>
    public Guid? UserId { get; set; }
    /// <summary>The in-app notification this is the e-mail copy of; its EmailStatus follows this row.</summary>
    public Guid? NotificationId { get; set; }
    /// <summary>With UserId, stops a sweep from queueing the same condition twice for an event whose in-app channel is off.</summary>
    public string? DedupeKey { get; set; }
    public string? AttachmentName { get; set; }
    public string? AttachmentContentType { get; set; }
    public byte[]? AttachmentContent { get; set; }
}

/// <summary>
/// Configuration of one event of the notification catalogue (Setup › Notifications). The catalogue (keys, placeholders,
/// which scopes make sense) lives in <c>Infrastructure/NotificationCatalog.cs</c>; this row holds what administrators change.
/// </summary>
public sealed class NotificationEventSetting : AuditableEntity
{
    public string EventKey { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool InApp { get; set; } = true;
    public bool Email { get; set; }
    /// <summary>Role names (JSON array) whose members are notified, within the affected building when there is one.</summary>
    public string RolesJson { get; set; } = "[]";
    /// <summary>Specific user ids (JSON array) always notified.</summary>
    public string UserIdsJson { get; set; } = "[]";
    public bool ToBuildingManagers { get; set; }
    public bool ToAssignedTechnician { get; set; }
    public bool ToRequester { get; set; }
    public int? LeadDays { get; set; }
    public bool Optional { get; set; }
    public string SubjectEn { get; set; } = "";
    public string? SubjectAr { get; set; }
    public string BodyEn { get; set; } = "";
    public string? BodyAr { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedByName { get; set; }
}

/// <summary>A user's own switches for one optional event (My notifications). No row = the administrator's defaults.</summary>
public sealed class UserNotificationPreference
{
    public Guid UserId { get; set; }
    public string EventKey { get; set; } = "";
    public bool InApp { get; set; } = true;
    public bool Email { get; set; } = true;
}
