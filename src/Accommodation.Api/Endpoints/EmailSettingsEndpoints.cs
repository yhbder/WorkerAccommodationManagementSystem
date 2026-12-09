using System.Diagnostics;
using System.Net.Mail;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Settings;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Setup › Email account: the outgoing SMTP account (password protected at rest, never returned), a test send, and the
/// e-mail log (the outbox) with retry. Permission EmailSetup.View / EmailSetup.Edit (administrators by default).
/// </summary>
public static class EmailSettingsEndpoints
{
    private static readonly string View = Features.Permission(Features.EmailSetup, PermissionAction.View);
    private static readonly string Edit = Features.Permission(Features.EmailSetup, PermissionAction.Edit);

    public static IEndpointRouteBuilder MapEmailSettings(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/settings/email").WithTags("Email setup");
        g.MapGet("", GetAsync).RequireAuthorization(View).WithSummary("The outgoing mail account (no password; HasPassword says whether one is stored).");
        g.MapPut("", SaveAsync).RequireAuthorization(Edit).WithSummary("Save the account; an empty Password keeps the stored one, ClearPassword removes it.");
        g.MapPost("test", SendTestAsync).RequireAuthorization(Edit).WithSummary("Send a test e-mail through the saved account and report the outcome.");
        g.MapGet("outbox", OutboxAsync).RequireAuthorization(View).WithSummary("The e-mail log: paged, newest first; filters status, search.");
        g.MapGet("outbox/summary", SummaryAsync).RequireAuthorization(View);
        g.MapGet("outbox/{id:guid}", OutboxDetailAsync).RequireAuthorization(View);
        g.MapPost("outbox/{id:guid}/retry", RetryAsync).RequireAuthorization(Edit).WithSummary("Queue a failed or waiting message for the next dispatcher pass.");
        return app;
    }

    private static async Task<IResult> GetAsync(AppDbContext db, EmailAccountResolver accounts, CancellationToken ct) =>
        Results.Ok(ToDto(await db.EmailAccountSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == EmailAccountSettings.SingletonId, ct), accounts));

    private static async Task<IResult> SaveAsync(SaveEmailAccountSettingsRequest request, HttpContext http, AppDbContext db, EmailAccountResolver accounts, TimeProvider clock, CancellationToken ct)
    {
        var host = Clean(request.Host, nameof(request.Host), 200);
        var from = Clean(request.FromAddress, nameof(request.FromAddress), 200);
        var fromName = Clean(request.FromName, nameof(request.FromName), 200);
        var replyTo = Clean(request.ReplyTo, nameof(request.ReplyTo), 200);
        var username = Clean(request.Username, nameof(request.Username), 200);
        if (request.Port is < 1 or > 65535) throw ApiProblemException.Validation(nameof(request.Port), "The port must be between 1 and 65535.");
        if (host is not null && (host.Any(char.IsWhiteSpace) || Uri.CheckHostName(host) == UriHostNameType.Unknown))
            throw ApiProblemException.Validation(nameof(request.Host), "Enter a host name or IP address, e.g. smtp.office365.com.");
        if (from is not null && !IsAddress(from)) throw ApiProblemException.Validation(nameof(request.FromAddress), "Enter a valid e-mail address.");
        if (replyTo is not null && !IsAddress(replyTo)) throw ApiProblemException.Validation(nameof(request.ReplyTo), "Enter a valid e-mail address.");
        if (request.Enabled && host is null) throw ApiProblemException.Validation(nameof(request.Host), "An enabled account needs a host.");
        if (request.Enabled && from is null) throw ApiProblemException.Validation(nameof(request.FromAddress), "An enabled account needs a from address.");
        if (request.Password is { Length: > 500 }) throw ApiProblemException.Validation(nameof(request.Password), "The password is too long.");

        var s = await db.EmailAccountSettings.FirstOrDefaultAsync(x => x.Id == EmailAccountSettings.SingletonId, ct);
        if (s is null) { s = new EmailAccountSettings(); db.EmailAccountSettings.Add(s); }
        s.Enabled = request.Enabled;
        s.Host = host;
        s.Port = request.Port;
        s.Security = request.Security;
        s.Username = username;
        s.FromAddress = from;
        s.FromName = fromName;
        s.ReplyTo = replyTo;
        if (request.ClearPassword) s.PasswordProtected = null;
        else if (!string.IsNullOrEmpty(request.Password)) s.PasswordProtected = accounts.Protect(request.Password);
        s.UpdatedAt = clock.GetUtcNow();
        s.UpdatedByName = http.User.DisplayName();
        await db.SaveChangesAsync(ct);
        accounts.Invalidate();
        return Results.Ok(ToDto(s, accounts));
    }

    /// <summary>Sends through the saved account (or the fallback when it is disabled) and keeps the message in the log either way.</summary>
    private static async Task<IResult> SendTestAsync(SendTestEmailRequest request, HttpContext http, AppDbContext db, EmailAccountResolver accounts, IEmailSender sender, EmailOutbox outbox, TimeProvider clock, CancellationToken ct)
    {
        var to = request.To?.Trim() ?? "";
        if (!IsAddress(to)) throw ApiProblemException.Validation(nameof(request.To), "Enter a valid e-mail address.");
        var row = await db.EmailAccountSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == EmailAccountSettings.SingletonId, ct);
        var account = accounts.FromSettings(row) ?? accounts.ServerFallback();
        var now = clock.GetUtcNow();
        var message = new EmailMessage([to], "CPC Accommodation test e-mail",
            $"This is a test message sent from the CPC Workers' Accommodation system by {http.User.DisplayName()} on {now:yyyy-MM-dd HH:mm} UTC.\r\n\r\n" +
            $"Account: {(account.IsPickup ? "pickup folder" : $"{account.Host}:{account.Port} ({account.Security})")}, from {account.From}.\r\n\r\nIf you can read this, outgoing mail is configured correctly.");
        var log = outbox.Enqueue(message, EmailOutboxMessage.KindTest, http.User.UserId());
        var watch = Stopwatch.StartNew();
        string? error = null;
        try
        {
            await sender.SendAsync(message, account, ct);
            log.Status = EmailMessageStatus.Sent; log.SentAt = clock.GetUtcNow(); log.SentVia = account.Source; log.NextAttemptAt = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = Describe(ex);
            log.Status = EmailMessageStatus.Failed; log.LastError = error.Length > 1000 ? error[..1000] : error; log.NextAttemptAt = null;
        }
        log.Attempts = 1;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new SendTestEmailResultDto(error is null, error, (int)watch.ElapsedMilliseconds, log.Id, account.Source));
    }

    private static async Task<IResult> OutboxAsync([AsParameters] OutboxQuery query, AppDbContext db, CancellationToken ct)
    {
        var q = db.EmailOutbox.AsNoTracking();
        if (query.Status is { } status) q = q.Where(m => m.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.Trim();
            q = q.Where(m => m.To.Contains(s) || m.Subject.Contains(s) || m.Kind == s || (m.LastError != null && m.LastError.Contains(s)));
        }
        var take = Math.Clamp(query.Take is null or <= 0 ? 50 : query.Take.Value, 1, 200);
        var skip = Math.Max(0, query.Skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(m => m.CreatedAt).Skip(skip).Take(take).Select(m => ToDto(m)).ToListAsync(ct);
        return Results.Ok(new PagedResult<EmailMessageDto>(items, total, skip, take));
    }

    public sealed class OutboxQuery
    {
        public EmailMessageStatus? Status { get; set; }
        public string? Search { get; set; }
        public int? Skip { get; set; }
        public int? Take { get; set; }
    }

    private static async Task<IResult> SummaryAsync(AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddHours(-24);
        var pending = await db.EmailOutbox.CountAsync(m => m.Status == EmailMessageStatus.Pending, ct);
        var failed = await db.EmailOutbox.CountAsync(m => m.Status == EmailMessageStatus.Failed, ct);
        var sent = await db.EmailOutbox.CountAsync(m => m.Status == EmailMessageStatus.Sent && m.SentAt >= since, ct);
        var last = await db.EmailOutbox.Where(m => m.Status == EmailMessageStatus.Sent).MaxAsync(m => m.SentAt, ct);
        return Results.Ok(new EmailOutboxSummaryDto(pending, failed, sent, last));
    }

    private static async Task<IResult> OutboxDetailAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var m = await db.EmailOutbox.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return Results.Problem(title: "E-mail not found", statusCode: 404);
        // A waiting sign-in code or reset link is never shown either: the log says a mail went out, not what would let someone sign in.
        var body = m.Kind == EmailOutboxMessage.KindAuth ? EmailOutbox.RedactedBody : m.Body;
        return Results.Ok(new EmailMessageDetailDto(ToDto(m), body));
    }

    private static async Task<IResult> RetryAsync(Guid id, EmailOutbox outbox, CancellationToken ct)
    {
        var m = await outbox.RetryAsync(id, ct);
        return m is null ? Results.Problem(title: "E-mail not found", statusCode: 404) : Results.Ok(ToDto(m));
    }

    public static EmailMessageDto ToDto(EmailOutboxMessage m) =>
        new(m.Id, m.To, m.Subject, m.Status, m.Attempts, m.LastError, m.CreatedAt, m.NextAttemptAt, m.SentAt, m.Kind, m.AttachmentName, m.SentVia);

    private static EmailAccountSettingsDto ToDto(EmailAccountSettings? s, EmailAccountResolver accounts)
    {
        var fallback = accounts.ServerFallback();
        var fallbackText = fallback.IsPickup ? "Pickup" : $"{fallback.Host}:{fallback.Port}";
        var active = accounts.FromSettings(s) is not null ? ResolvedEmailAccount.SourceAccount : fallback.Source;
        s ??= new EmailAccountSettings();
        return new EmailAccountSettingsDto(s.Enabled, s.Host, s.Port, s.Security, s.Username, s.PasswordProtected is not null, s.FromAddress, s.FromName, s.ReplyTo,
            s.UpdatedAt, s.UpdatedByName, fallbackText, active);
    }

    private static string? Clean(string? value, string field, int max)
    {
        var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (v is { Length: var n } && n > max) throw ApiProblemException.Validation(field, $"At most {max} characters.");
        return v;
    }

    private static bool IsAddress(string value) => MailAddress.TryCreate(value, out var a) && a.Address == value && value.Contains('@');

    /// <summary>The failure as the administrator should read it; never the credentials.</summary>
    private static string Describe(Exception ex)
    {
        var root = ex.GetBaseException();
        return root switch
        {
            System.Net.Sockets.SocketException se => $"Cannot reach the server: {se.Message}",
            SmtpFailedRecipientException fr => $"The server refused the recipient {fr.FailedRecipient}: {fr.Message}",
            SmtpException sm => $"SMTP error ({sm.StatusCode}): {sm.Message}",
            System.Security.Authentication.AuthenticationException ae => $"TLS handshake failed: {ae.Message}",
            OperationCanceledException => "The server did not answer in time.",
            _ => root.Message
        };
    }
}
