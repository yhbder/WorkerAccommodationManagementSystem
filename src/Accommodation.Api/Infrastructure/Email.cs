using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// SMTP settings. With no Host the sender writes .eml files to <see cref="PickupDirectory"/> instead, which is what
/// development and the test environment use. The password belongs in user-secrets (Email:Password).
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
    public bool Configured => !string.IsNullOrWhiteSpace(Host);
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

public sealed record EmailMessage(IReadOnlyList<string> To, string Subject, string TextBody, IReadOnlyList<EmailAttachment>? Attachments = null);

public interface IEmailSender
{
    /// <summary>Delivers one message; throws when delivery fails so the caller can retry later.</summary>
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>Plain SMTP through the BCL client, or a pickup directory when no host is configured.</summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options, IHostEnvironment env, ILogger<SmtpEmailSender> log) : IEmailSender
{
    private readonly EmailOptions _opt = options.Value;

    public string PickupFullPath => Path.IsPathRooted(_opt.PickupDirectory) ? _opt.PickupDirectory : Path.Combine(env.ContentRootPath, _opt.PickupDirectory);

    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        if (message.To.Count == 0) throw new InvalidOperationException("The message has no recipient.");

        using var mail = new MailMessage { From = new MailAddress(_opt.From, _opt.FromName), Subject = message.Subject, Body = message.TextBody, IsBodyHtml = false };
        foreach (var to in message.To) mail.To.Add(new MailAddress(to));
        foreach (var a in message.Attachments ?? [])
            mail.Attachments.Add(new Attachment(new MemoryStream(a.Content), a.FileName, a.ContentType));

        using var client = new SmtpClient();
        if (_opt.Configured)
        {
            client.Host = _opt.Host!;
            client.Port = _opt.Port;
            client.EnableSsl = _opt.UseSsl;
            if (!string.IsNullOrEmpty(_opt.User)) client.Credentials = new NetworkCredential(_opt.User, _opt.Password);
        }
        else
        {
            Directory.CreateDirectory(PickupFullPath);
            client.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            client.PickupDirectoryLocation = PickupFullPath;
        }
        await client.SendMailAsync(mail, ct);
        log.LogInformation("E-mail \"{Subject}\" to {Recipients} {Where}", message.Subject, string.Join(", ", message.To),
            _opt.Configured ? $"sent via {_opt.Host}" : $"written to {PickupFullPath}");
    }
}
