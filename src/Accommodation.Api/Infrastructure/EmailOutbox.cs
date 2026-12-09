using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Notifications;
using Accommodation.Contracts.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// The DB-backed outbox every outgoing e-mail goes through. <see cref="Enqueue"/> adds a row to the caller's unit of
/// work (notifications); <see cref="EnqueueAndSendNowAsync"/> saves the row and tries to deliver at once, falling
/// back to the queue when the server is down (sign-in codes, reset links, scheduled reports, so the user does not wait
/// for the next dispatcher pass when the server is fine). <see cref="DrainAsync"/> is the dispatcher's pass: due rows
/// are sent with exponential backoff and a linked in-app notification's EmailStatus follows the outcome.
/// </summary>
public sealed class EmailOutbox(AppDbContext db, IEmailSender sender, IOptions<NotificationOptions> options, TimeProvider clock, ILogger<EmailOutbox> log)
{
    public const int MaxAddressLength = 2000;

    public EmailOutboxMessage Enqueue(EmailMessage message, string kind, Guid? userId = null, Guid? notificationId = null, string? dedupeKey = null)
    {
        var attachment = message.Attachments is { Count: > 0 } a ? a[0] : null;
        var row = new EmailOutboxMessage
        {
            Id = Guid.NewGuid(),
            To = Truncate(string.Join("; ", message.To), MaxAddressLength),
            Subject = Truncate(message.Subject, 500),
            Body = message.TextBody,
            ReplyTo = message.ReplyTo,
            Status = EmailMessageStatus.Pending,
            CreatedAt = clock.GetUtcNow(),
            NextAttemptAt = clock.GetUtcNow(),
            Kind = kind,
            UserId = userId,
            NotificationId = notificationId,
            DedupeKey = dedupeKey,
            AttachmentName = attachment?.FileName,
            AttachmentContentType = attachment?.ContentType,
            AttachmentContent = attachment?.Content
        };
        db.EmailOutbox.Add(row);
        return row;
    }

    /// <summary>Queues and tries once right away. Returns true when the mail went out now; false when it stays queued for the dispatcher.</summary>
    public async Task<bool> EnqueueAndSendNowAsync(EmailMessage message, string kind, Guid? userId, CancellationToken ct)
    {
        var row = Enqueue(message, kind, userId);
        await db.SaveChangesAsync(ct);
        return await TrySendAsync(row, clock.GetUtcNow(), ct);
    }

    /// <summary>Sends due rows (at most <paramref name="batch"/>). Returns the number sent.</summary>
    public async Task<int> DrainAsync(DateTimeOffset now, int batch, CancellationToken ct)
    {
        var due = await db.EmailOutbox
            .Where(m => m.Status == EmailMessageStatus.Pending && m.NextAttemptAt <= now)
            .OrderBy(m => m.NextAttemptAt).Take(batch).ToListAsync(ct);
        var sent = 0;
        foreach (var row in due)
            if (await TrySendAsync(row, now, ct)) sent++;
        return sent;
    }

    /// <summary>Puts a failed (or waiting) message back in line for the next pass with a fresh attempt budget.</summary>
    public async Task<EmailOutboxMessage?> RetryAsync(Guid id, CancellationToken ct)
    {
        var row = await db.EmailOutbox.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row is null || row.Status == EmailMessageStatus.Sent) return row;
        row.Status = EmailMessageStatus.Pending;
        row.Attempts = 0;
        row.NextAttemptAt = clock.GetUtcNow();
        await SyncNotificationAsync(row, ct);
        await db.SaveChangesAsync(ct);
        return row;
    }

    private async Task<bool> TrySendAsync(EmailOutboxMessage row, DateTimeOffset now, CancellationToken ct)
    {
        row.Attempts++;
        try
        {
            var message = new EmailMessage(Recipients(row.To), row.Subject, row.Body,
                row.AttachmentContent is null ? null : [new EmailAttachment(row.AttachmentName ?? "attachment", row.AttachmentContentType ?? "application/octet-stream", row.AttachmentContent)],
                row.ReplyTo);
            row.SentVia = await sender.SendAsync(message, ct);
            row.Status = EmailMessageStatus.Sent;
            row.SentAt = now;
            row.LastError = null;
            row.NextAttemptAt = null;
            Redact(row);
            await SyncNotificationAsync(row, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            row.LastError = Truncate(ex.GetBaseException().Message, 1000);
            if (row.Attempts >= Math.Max(1, options.Value.MaxEmailAttempts)) { row.Status = EmailMessageStatus.Failed; row.NextAttemptAt = null; Redact(row); }
            else row.NextAttemptAt = clock.GetUtcNow() + Backoff(row.Attempts);   // counted from the failure, not from the start of the pass
            await SyncNotificationAsync(row, ct);
            await db.SaveChangesAsync(ct);
            log.LogWarning("E-mail {Id} ({Kind}) to {To} failed on attempt {Attempt}: {Error}", row.Id, row.Kind, row.To, row.Attempts, row.LastError);
            return false;
        }
    }

    private async Task SyncNotificationAsync(EmailOutboxMessage row, CancellationToken ct)
    {
        if (row.NotificationId is not { } nid) return;
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == nid, ct);
        if (n is null) return;
        n.EmailAttempts = row.Attempts;
        n.EmailError = row.LastError;
        n.NextEmailAttemptAt = row.NextAttemptAt;
        n.EmailSentAt = row.SentAt;
        n.EmailStatus = row.Status switch
        {
            EmailMessageStatus.Sent => NotificationEmailStatus.Sent,
            EmailMessageStatus.Failed => NotificationEmailStatus.Failed,
            _ => NotificationEmailStatus.Pending
        };
    }

    /// <summary>Sign-in codes and reset links are kept only while a retry may still need them: once the row is final the text is dropped.</summary>
    public const string RedactedBody = "(sign-in code or password link: text not kept)";

    public static void Redact(EmailOutboxMessage row)
    {
        if (row.Kind == EmailOutboxMessage.KindAuth && row.Status != EmailMessageStatus.Pending) row.Body = RedactedBody;
    }

    /// <summary>1 min, 5 min, 15 min, then hourly.</summary>
    public static TimeSpan Backoff(int attempts) => attempts switch { <= 1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(15), _ => TimeSpan.FromHours(1) };

    public static List<string> Recipients(string list) =>
        list.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
