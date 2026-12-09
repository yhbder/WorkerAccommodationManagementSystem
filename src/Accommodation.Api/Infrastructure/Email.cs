using System.Net;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Server-side SMTP settings (appsettings / environment): the fallback while no account is enabled under Setup › Email
/// account. With no Host the sender writes .eml files to <see cref="PickupDirectory"/>, which is what development and
/// the test environment use. A password here belongs in user-secrets or an environment variable (Email:Password).
/// </summary>
public sealed class EmailOptions
{
    public const string Section = "Email";
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string? User { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "accommodation@cpc.local";
    public string FromName { get; set; } = "CPC Accommodation";
    public string PickupDirectory { get; set; } = "App_Data/mail";
    /// <summary>Seconds a connection or send may take before it counts as failed (the outbox retries later).</summary>
    public int TimeoutSeconds { get; set; } = 20;
    public bool Configured => !string.IsNullOrWhiteSpace(Host);
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

public sealed record EmailMessage(IReadOnlyList<string> To, string Subject, string TextBody, IReadOnlyList<EmailAttachment>? Attachments = null, string? ReplyTo = null);

/// <summary>
/// The account outgoing mail goes through right now: the administrators' account (Setup › Email account) when it is
/// enabled and complete, else the server configuration, else the pickup folder.
/// </summary>
public sealed record ResolvedEmailAccount(string Source, string? Host, int Port, SmtpSecurity Security, string? Username, string? Password,
    string From, string FromName, string? ReplyTo, string? PickupDirectory)
{
    public const string SourceAccount = "Account";
    public const string SourceServer = "Server";
    public const string SourcePickup = "Pickup";
    public bool IsPickup => Source == SourcePickup;
}

public interface IEmailSender
{
    /// <summary>Delivers one message through the active account; throws when delivery fails so the outbox can retry later. Returns the source used.</summary>
    Task<string> SendAsync(EmailMessage message, CancellationToken ct);

    /// <summary>Delivers one message through an explicit account (the test send after saving the settings).</summary>
    Task SendAsync(EmailMessage message, ResolvedEmailAccount account, CancellationToken ct);
}

/// <summary>
/// Reads the stored account (cached for a short while per process) and unprotects its password. Registered as a
/// singleton; the settings endpoint calls <see cref="Invalidate"/> after a save.
/// </summary>
public sealed class EmailAccountResolver(IServiceScopeFactory scopes, IDataProtectionProvider protection, IOptions<EmailOptions> options, IHostEnvironment env, TimeProvider clock)
{
    public const string ProtectorPurpose = "EmailAccount.Password";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    private readonly IDataProtector _protector = protection.CreateProtector(ProtectorPurpose);
    private ResolvedEmailAccount? _cached;
    private DateTimeOffset _cachedAt;

    public IDataProtector Protector => _protector;

    public string PickupFullPath => Path.IsPathRooted(options.Value.PickupDirectory) ? options.Value.PickupDirectory : Path.Combine(env.ContentRootPath, options.Value.PickupDirectory);

    /// <summary>What applies while the stored account is not usable: the server relay or the pickup folder.</summary>
    public ResolvedEmailAccount ServerFallback()
    {
        var o = options.Value;
        return o.Configured
            ? new ResolvedEmailAccount(ResolvedEmailAccount.SourceServer, o.Host, o.Port, o.UseSsl ? SmtpSecurity.StartTls : SmtpSecurity.None, o.User, o.Password, o.From, o.FromName, null, null)
            : new ResolvedEmailAccount(ResolvedEmailAccount.SourcePickup, null, 0, SmtpSecurity.None, null, null, o.From, o.FromName, null, PickupFullPath);
    }

    /// <summary>The account for a stored row, with its password unprotected; null when the row cannot be used.</summary>
    public ResolvedEmailAccount? FromSettings(EmailAccountSettings? s)
    {
        if (s is null || !s.IsUsable) return null;
        return new ResolvedEmailAccount(ResolvedEmailAccount.SourceAccount, s.Host!.Trim(), s.Port, s.Security, Blank(s.Username), Unprotect(s.PasswordProtected),
            s.FromAddress!.Trim(), Blank(s.FromName) ?? options.Value.FromName, Blank(s.ReplyTo), null);
    }

    public async Task<ResolvedEmailAccount> ResolveAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (_cached is not null && now - _cachedAt < CacheFor) return _cached;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.EmailAccountSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == EmailAccountSettings.SingletonId, ct);
        var resolved = FromSettings(row) ?? ServerFallback();
        _cached = resolved;
        _cachedAt = now;
        return resolved;
    }

    public void Invalidate() => _cached = null;

    public string Protect(string password) => _protector.Protect(password);

    public string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try { return _protector.Unprotect(protectedValue); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }   // key ring changed: behaves as "no password" until re-entered
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>
/// SMTP through the BCL client (plain or STARTTLS), a small implicit-TLS client for port 465 (the BCL client only
/// does STARTTLS), or the pickup folder. The password is never logged.
/// </summary>
public sealed class SmtpEmailSender(EmailAccountResolver accounts, IOptions<EmailOptions> options, ILogger<SmtpEmailSender> log) : IEmailSender
{
    public async Task<string> SendAsync(EmailMessage message, CancellationToken ct)
    {
        var account = await accounts.ResolveAsync(ct);
        await SendAsync(message, account, ct);
        return account.Source;
    }

    public async Task SendAsync(EmailMessage message, ResolvedEmailAccount account, CancellationToken ct)
    {
        if (message.To.Count == 0) throw new InvalidOperationException("The message has no recipient.");
        using var mail = Build(message, account);
        var timeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.TimeoutSeconds, 5, 120));

        if (account.IsPickup)
        {
            Directory.CreateDirectory(account.PickupDirectory!);
            using var pickup = new SmtpClient { DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory, PickupDirectoryLocation = account.PickupDirectory };
            await pickup.SendMailAsync(mail, ct);
            log.LogInformation("E-mail \"{Subject}\" to {Recipients} written to {Folder}", message.Subject, string.Join(", ", message.To), account.PickupDirectory);
            return;
        }

        if (account.Security == SmtpSecurity.Ssl)
        {
            await ImplicitTlsSmtp.SendAsync(mail, account, timeout, ct);
        }
        else
        {
            using var client = new SmtpClient(account.Host!, account.Port) { EnableSsl = account.Security == SmtpSecurity.StartTls, Timeout = (int)timeout.TotalMilliseconds };
            if (!string.IsNullOrEmpty(account.Username)) client.Credentials = new NetworkCredential(account.Username, account.Password ?? "");
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timer.CancelAfter(timeout);
            await client.SendMailAsync(mail, timer.Token);
        }
        log.LogInformation("E-mail \"{Subject}\" to {Recipients} sent via {Host}:{Port} ({Source})", message.Subject, string.Join(", ", message.To), account.Host, account.Port, account.Source);
    }

    private static MailMessage Build(EmailMessage message, ResolvedEmailAccount account)
    {
        var mail = new MailMessage { From = new MailAddress(account.From, account.FromName), Subject = message.Subject, Body = message.TextBody, IsBodyHtml = false, SubjectEncoding = Encoding.UTF8 };   // no explicit body encoding: ASCII text stays readable 7-bit, Arabic goes UTF-8/base64
        foreach (var to in message.To) mail.To.Add(new MailAddress(to));
        var replyTo = message.ReplyTo ?? account.ReplyTo;
        if (!string.IsNullOrWhiteSpace(replyTo)) mail.ReplyToList.Add(new MailAddress(replyTo));
        foreach (var a in message.Attachments ?? [])
            mail.Attachments.Add(new System.Net.Mail.Attachment(new MemoryStream(a.Content), a.FileName, a.ContentType));
        return mail;
    }
}

/// <summary>
/// Minimal SMTP over implicit TLS (RFC 8314, port 465), which <see cref="SmtpClient"/> does not support. The message
/// bytes come from the BCL's own MIME writer (pickup folder into a temporary directory), so headers, encodings and
/// attachments are exactly what the STARTTLS path sends.
/// </summary>
public static class ImplicitTlsSmtp
{
    public static async Task SendAsync(MailMessage mail, ResolvedEmailAccount account, TimeSpan timeout, CancellationToken ct)
    {
        var bytes = await SerializeAsync(mail, ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var token = cts.Token;

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(account.Host!, account.Port, token);
        await using var ssl = new SslStream(tcp.GetStream(), false);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = account.Host }, token);
        using var reader = new StreamReader(ssl, Encoding.ASCII, false, 1024, leaveOpen: true);
        await using var writer = new StreamWriter(ssl, new UTF8Encoding(false), 1024, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };

        await ExpectAsync(reader, 220, token);
        await CommandAsync(writer, reader, $"EHLO {Dns.GetHostName()}", 250, token);
        if (!string.IsNullOrEmpty(account.Username))
        {
            var plain = Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{account.Username}\0{account.Password ?? ""}"));
            await CommandAsync(writer, reader, $"AUTH PLAIN {plain}", 235, token);
        }
        await CommandAsync(writer, reader, $"MAIL FROM:<{mail.From!.Address}>", 250, token);
        foreach (var to in mail.To.Concat(mail.CC).Concat(mail.Bcc))
            await CommandAsync(writer, reader, $"RCPT TO:<{to.Address}>", 250, token);
        await CommandAsync(writer, reader, "DATA", 354, token);
        await ssl.WriteAsync(bytes, token);
        await writer.WriteAsync("\r\n.\r\n");
        await ExpectAsync(reader, 250, token);
        try { await CommandAsync(writer, reader, "QUIT", 221, token); } catch (IOException) { /* the server may close first */ }
    }

    /// <summary>The RFC 5322 bytes of the message, with the pickup-only X-Sender / X-Receiver lines removed and lines dot-stuffed.</summary>
    public static async Task<byte[]> SerializeAsync(MailMessage mail, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "cpc-smtp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using (var pickup = new SmtpClient { DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory, PickupDirectoryLocation = dir })
                await pickup.SendMailAsync(mail, ct);
            var file = Directory.EnumerateFiles(dir, "*.eml").Single();
            var text = await File.ReadAllTextAsync(file, Encoding.UTF8, ct);
            var lines = text.Split("\r\n").ToList();
            var headerEnd = lines.IndexOf("");
            var kept = lines.Where((l, i) => i >= headerEnd || !(l.StartsWith("X-Sender:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("X-Receiver:", StringComparison.OrdinalIgnoreCase)))
                            .Select(l => l.StartsWith('.') ? "." + l : l);
            var body = string.Join("\r\n", kept);
            return Encoding.UTF8.GetBytes(body.TrimEnd('\r', '\n'));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp */ }
        }
    }

    private static async Task CommandAsync(StreamWriter writer, StreamReader reader, string command, int expected, CancellationToken ct)
    {
        await writer.WriteLineAsync(command.AsMemory(), ct);
        await ExpectAsync(reader, expected, ct);
    }

    private static async Task ExpectAsync(StreamReader reader, int expected, CancellationToken ct)
    {
        string? line;
        var last = "";
        do
        {
            line = await reader.ReadLineAsync(ct) ?? throw new IOException("The SMTP server closed the connection.");
            last = line;
        }
        while (line.Length >= 4 && line[3] == '-');
        if (last.Length < 3 || !int.TryParse(last.AsSpan(0, 3), out var code) || code != expected)
            throw new SmtpException(SmtpStatusCode.GeneralFailure, $"SMTP server answered \"{last}\" (expected {expected}).");
    }
}
