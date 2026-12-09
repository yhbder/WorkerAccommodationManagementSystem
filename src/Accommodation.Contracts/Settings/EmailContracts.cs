namespace Accommodation.Contracts.Settings;

/// <summary>How the connection to the SMTP server is protected.</summary>
public enum SmtpSecurity
{
    /// <summary>Plain connection (a relay inside the company network).</summary>
    None,
    /// <summary>Plain connection upgraded with STARTTLS; the usual choice on port 587.</summary>
    StartTls,
    /// <summary>TLS from the first byte (implicit TLS); the usual choice on port 465.</summary>
    Ssl
}

/// <summary>
/// The outgoing mail account as administrators see it under Setup › Email account. The password never leaves the
/// server: <see cref="HasPassword"/> says whether one is stored. When the account is disabled or has no host, the
/// API falls back to the server configuration (<see cref="ServerFallback"/>): a relay set by IT, or the pickup folder.
/// </summary>
public sealed record EmailAccountSettingsDto(
    bool Enabled,
    string? Host,
    int Port,
    SmtpSecurity Security,
    string? Username,
    bool HasPassword,
    string? FromAddress,
    string? FromName,
    string? ReplyTo,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    /// <summary>"Smtp host:port" when IT configured a relay in the server settings, "Pickup folder" otherwise: what is used while this account is disabled.</summary>
    string ServerFallback,
    /// <summary>What outgoing mail uses right now: "Account", "Server" or "Pickup".</summary>
    string ActiveSource);

/// <summary>
/// Saves the account. <paramref name="Password"/> null or empty keeps the stored password; a value replaces it;
/// <paramref name="ClearPassword"/> removes it (for a relay without authentication).
/// </summary>
public sealed record SaveEmailAccountSettingsRequest(
    bool Enabled,
    string? Host,
    int Port,
    SmtpSecurity Security,
    string? Username,
    string? Password,
    bool ClearPassword,
    string? FromAddress,
    string? FromName,
    string? ReplyTo);

public sealed record SendTestEmailRequest(string To);

/// <summary>The outcome of a test send, as the page shows it; the message is also kept in the e-mail log.</summary>
public sealed record SendTestEmailResultDto(bool Succeeded, string? Error, int DurationMs, Guid MessageId, string Via);

/// <summary>Where a queued e-mail stands. Failed means every attempt was used up; Retry puts it back to Pending.</summary>
public enum EmailMessageStatus
{
    Pending,
    Sent,
    Failed
}

/// <summary>One row of the e-mail log (the outbox): who, what, when and what happened.</summary>
public sealed record EmailMessageDto(
    Guid Id,
    string To,
    string Subject,
    EmailMessageStatus Status,
    int Attempts,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? SentAt,
    /// <summary>Notification, Auth, Report or Test.</summary>
    string Kind,
    string? AttachmentName,
    /// <summary>Which account delivered it: Account, Server or Pickup (null until sent).</summary>
    string? SentVia);

public sealed record EmailMessageDetailDto(EmailMessageDto Message, string Body);

public sealed record EmailOutboxSummaryDto(int Pending, int Failed, int SentLast24Hours, DateTimeOffset? LastSentAt);

public sealed class EmailOutboxFilter
{
    public EmailMessageStatus? Status { get; set; }
    public string? Search { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 50;

    public string ToQuery()
    {
        var parts = new List<string> { $"skip={Skip}", $"take={Take}" };
        if (Status is { } s) parts.Add($"status={s}");
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search.Trim())}");
        return string.Join('&', parts);
    }
}
