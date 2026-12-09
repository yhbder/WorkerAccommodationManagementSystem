using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

/// <summary>
/// Setup › Email account and the e-mail log: the SMTP password is protected at rest and never returned, a test
/// send goes through the saved account (a throw-away SMTP listener on the loopback interface stands in for the
/// mail server), and every mail is a row in the outbox with retries, backoff and a retry budget.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EmailSetupTests(ApiFactory factory)
{
    private const string TestSecret = "Test-Smtp-Secret-1";   // a test-only value for the fake listener below, not a real credential

    private static SaveEmailAccountSettingsRequest Disabled() => new(false, null, 587, SmtpSecurity.StartTls, null, null, ClearPassword: true, null, null, null);

    /// <summary>Back to the pickup folder, which the rest of the suite relies on (sign-in codes are read from .eml files).</summary>
    private static async Task RestoreAsync(HttpClient admin)
    {
        using var r = await admin.PutAsJsonAsync("api/settings/email", Disabled(), ApiTestClient.Json);
        r.EnsureSuccessStatusCode();
    }

    private Task RunDispatcherAsync() => factory.Services.GetRequiredService<NotificationDispatcher>().RunOnceAsync(CancellationToken.None);

    private static async Task<EmailMessageDto> OutboxRowAsync(HttpClient admin, Guid id) =>
        (await admin.GetAsync<EmailMessageDetailDto>($"api/settings/email/outbox/{id}")).Message;

    [Fact]
    public async Task The_account_round_trips_with_the_password_protected_and_never_returned()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        try
        {
            var initial = await admin.GetAsync<EmailAccountSettingsDto>("api/settings/email");
            Assert.False(initial.HasPassword);
            Assert.Equal("Pickup", initial.ActiveSource);                 // the test host has no Email:Host, so mails go to the pickup folder

            using var saved = await admin.PutAsJsonAsync("api/settings/email",
                new SaveEmailAccountSettingsRequest(false, "smtp.test.local", 587, SmtpSecurity.StartTls, "mailer@test.local", TestSecret, false, "accommodation@test.local", "CPC Accommodation", "reply@test.local"), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var raw = await saved.Content.ReadAsStringAsync();
            Assert.DoesNotContain(TestSecret, raw);
            Assert.DoesNotContain("passwordProtected", raw, StringComparison.OrdinalIgnoreCase);
            var dto = System.Text.Json.JsonSerializer.Deserialize<EmailAccountSettingsDto>(raw, ApiTestClient.Json)!;
            Assert.True(dto.HasPassword);
            Assert.Equal("smtp.test.local", dto.Host);
            Assert.Equal("mailer@test.local", dto.Username);
            Assert.Equal(TestUsers.Admin.FullName, dto.UpdatedBy);

            // At rest the column holds a data-protection payload, not the password; the resolver can read it back.
            using (var scope = factory.Services.CreateScope())
            {
                var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailAccountSettings.AsNoTracking().SingleAsync();
                Assert.NotNull(row.PasswordProtected);
                Assert.DoesNotContain(TestSecret, row.PasswordProtected);
                Assert.Equal(TestSecret, factory.Services.GetRequiredService<EmailAccountResolver>().Unprotect(row.PasswordProtected));
            }

            // An empty password keeps the stored one; ClearPassword removes it.
            using var kept = await admin.PutAsJsonAsync("api/settings/email",
                new SaveEmailAccountSettingsRequest(false, "smtp.test.local", 587, SmtpSecurity.StartTls, "mailer@test.local", null, false, "accommodation@test.local", null, null), ApiTestClient.Json);
            Assert.True((await kept.ReadAsync<EmailAccountSettingsDto>()).HasPassword);
            using var cleared = await admin.PutAsJsonAsync("api/settings/email",
                new SaveEmailAccountSettingsRequest(false, "smtp.test.local", 587, SmtpSecurity.StartTls, "mailer@test.local", "", true, "accommodation@test.local", null, null), ApiTestClient.Json);
            Assert.False((await cleared.ReadAsync<EmailAccountSettingsDto>()).HasPassword);

            // Validation.
            async Task<string> Rejected(SaveEmailAccountSettingsRequest r)
            {
                using var resp = await admin.PutAsJsonAsync("api/settings/email", r, ApiTestClient.Json);
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
                return (await resp.ReadProblemAsync()).Errors.Keys.Single();
            }
            Assert.Equal("Port", await Rejected(new(false, "smtp.test.local", 0, SmtpSecurity.None, null, null, false, null, null, null)));
            Assert.Equal("Host", await Rejected(new(false, "not a host name", 25, SmtpSecurity.None, null, null, false, null, null, null)));
            Assert.Equal("Host", await Rejected(new(true, null, 25, SmtpSecurity.None, null, null, false, "a@test.local", null, null)));
            Assert.Equal("FromAddress", await Rejected(new(true, "smtp.test.local", 25, SmtpSecurity.None, null, null, false, null, null, null)));
            Assert.Equal("FromAddress", await Rejected(new(false, null, 25, SmtpSecurity.None, null, null, false, "no-at-sign", null, null)));
            Assert.Equal("ReplyTo", await Rejected(new(false, null, 25, SmtpSecurity.None, null, null, false, null, null, "bad reply")));

            // Camp managers hold every operational permission but not the e-mail setup.
            using var forbiddenGet = await faisal.GetAsync("api/settings/email");
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenGet.StatusCode);
            using var forbiddenPut = await faisal.PutAsJsonAsync("api/settings/email", Disabled(), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenPut.StatusCode);
            using var forbiddenLog = await faisal.GetAsync("api/settings/email/outbox");
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenLog.StatusCode);
        }
        finally { await RestoreAsync(admin); }
    }

    [Fact]
    public async Task A_test_email_goes_through_the_saved_account_and_lands_in_the_log()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        await using var smtp = new FakeSmtpServer();
        smtp.Start();
        try
        {
            using var saved = await admin.PutAsJsonAsync("api/settings/email",
                new SaveEmailAccountSettingsRequest(true, "127.0.0.1", smtp.Port, SmtpSecurity.None, "mailer@test.local", TestSecret, false, "accommodation@test.local", "CPC Accommodation", null), ApiTestClient.Json);
            Assert.Equal("Account", (await saved.ReadAsync<EmailAccountSettingsDto>()).ActiveSource);

            using var sent = await admin.PostAsync("api/settings/email/test", new SendTestEmailRequest("ops@test.local"), Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
            var result = await sent.ReadAsync<SendTestEmailResultDto>();
            Assert.True(result.Succeeded, result.Error);
            Assert.Equal("Account", result.Via);

            var message = Assert.Single(smtp.Messages);
            Assert.Contains("ops@test.local", message);
            Assert.Contains("test message", message);
            Assert.Contains(smtp.Commands, c => c.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(smtp.Commands, c => c.Contains("accommodation@test.local") && c.StartsWith("MAIL", StringComparison.OrdinalIgnoreCase));

            // The log: list, filter, detail and summary.
            var row = await OutboxRowAsync(admin, result.MessageId);
            Assert.Equal(EmailMessageStatus.Sent, row.Status);
            Assert.Equal("Test", row.Kind);
            Assert.Equal("Account", row.SentVia);
            Assert.Equal(1, row.Attempts);
            var listed = await admin.GetAsync<PagedResult<EmailMessageDto>>("api/settings/email/outbox?status=Sent&search=ops%40test.local");
            Assert.Contains(listed.Items, m => m.Id == result.MessageId);
            Assert.Contains("test message", (await admin.GetAsync<EmailMessageDetailDto>($"api/settings/email/outbox/{result.MessageId}")).Body);
            Assert.True((await admin.GetAsync<EmailOutboxSummaryDto>("api/settings/email/outbox/summary")).SentLast24Hours >= 1);
        }
        finally { await RestoreAsync(admin); }
    }

    [Fact]
    public async Task A_failed_mail_is_retried_with_backoff_until_the_budget_runs_out()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var closedPort = FreePort();                                    // nothing listens there: connections are refused at once
        try
        {
            using var saved = await admin.PutAsJsonAsync("api/settings/email",
                new SaveEmailAccountSettingsRequest(true, "127.0.0.1", closedPort, SmtpSecurity.None, null, null, false, "accommodation@test.local", null, null), ApiTestClient.Json);
            saved.EnsureSuccessStatusCode();

            using var sent = await admin.PostAsync("api/settings/email/test", new SendTestEmailRequest("ops@test.local"), Guid.NewGuid().ToString());
            var result = await sent.ReadAsync<SendTestEmailResultDto>();
            Assert.False(result.Succeeded);
            Assert.NotNull(result.Error);
            Assert.DoesNotContain(TestSecret, result.Error);
            var row = await OutboxRowAsync(admin, result.MessageId);
            Assert.Equal(EmailMessageStatus.Failed, row.Status);        // a test send is one attempt, not a queued retry
            Assert.Null(row.NextAttemptAt);

            // Retry puts it back in line with a fresh budget; the dispatcher fails again and backs off a minute.
            using var retried = await admin.PostAsync($"api/settings/email/outbox/{result.MessageId}/retry", new { });
            var queued = await retried.ReadAsync<EmailMessageDto>();
            Assert.Equal(EmailMessageStatus.Pending, queued.Status);
            Assert.Equal(0, queued.Attempts);

            await RunDispatcherAsync();
            row = await OutboxRowAsync(admin, result.MessageId);
            Assert.Equal(EmailMessageStatus.Pending, row.Status);
            Assert.Equal(1, row.Attempts);
            Assert.NotNull(row.LastError);
            Assert.InRange(row.NextAttemptAt!.Value - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(70));

            await RunDispatcherAsync();                                   // not due yet: untouched
            Assert.Equal(1, (await OutboxRowAsync(admin, result.MessageId)).Attempts);

            Assert.Equal(TimeSpan.FromMinutes(1), EmailOutbox.Backoff(1));
            Assert.Equal(TimeSpan.FromMinutes(5), EmailOutbox.Backoff(2));
            Assert.Equal(TimeSpan.FromMinutes(15), EmailOutbox.Backoff(3));
            Assert.Equal(TimeSpan.FromHours(1), EmailOutbox.Backoff(4));
            Assert.Equal(TimeSpan.FromHours(1), EmailOutbox.Backoff(12));

            // One attempt left in the budget: the next failure is final.
            Guid exhausted;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var max = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<NotificationOptions>>().Value.MaxEmailAttempts;
                var r = new EmailOutboxMessage { Id = Guid.NewGuid(), To = "ops@test.local", Subject = "budget", Body = "budget", Status = EmailMessageStatus.Pending, Attempts = max - 1, CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-1), Kind = EmailOutboxMessage.KindTest };
                db.EmailOutbox.Add(r);
                await db.SaveChangesAsync();
                exhausted = r.Id;
            }
            await RunDispatcherAsync();
            var dead = await OutboxRowAsync(admin, exhausted);
            Assert.Equal(EmailMessageStatus.Failed, dead.Status);
            Assert.Null(dead.NextAttemptAt);
            Assert.True((await admin.GetAsync<EmailOutboxSummaryDto>("api/settings/email/outbox/summary")).Failed >= 1);

            // Fix the account (back to the pickup folder), make the waiting row due, and it goes out.
            await RestoreAsync(admin);
            using (var scope = factory.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailOutbox.Where(m => m.Id == result.MessageId)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
            await RunDispatcherAsync();
            row = await OutboxRowAsync(admin, result.MessageId);
            Assert.Equal(EmailMessageStatus.Sent, row.Status);
            Assert.Equal("Pickup", row.SentVia);
            Assert.Equal(2, row.Attempts);
            var files = Directory.EnumerateFiles(Path.Combine(factory.AttachmentsRoot, "mail"), "*.eml").OrderByDescending(File.GetLastWriteTimeUtc).Take(5);
            Assert.Contains(await Task.WhenAll(files.Select(f => File.ReadAllTextAsync(f))), c => c.Contains("ops@test.local") && c.Contains("test e-mail"));
        }
        finally { await RestoreAsync(admin); }
    }

    [Fact]
    public async Task Sign_in_codes_go_through_the_outbox_but_their_text_is_not_kept_for_reading()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);              // signing in as the administrator mails an MFA code
        var rows = await admin.GetAsync<PagedResult<EmailMessageDto>>($"api/settings/email/outbox?search={Uri.EscapeDataString(TestUsers.Admin.Email)}&take=5");
        var auth = rows.Items.First(m => m.Kind == "Auth");
        Assert.Equal(EmailMessageStatus.Sent, auth.Status);
        Assert.Equal("Pickup", auth.SentVia);
        var detail = await admin.GetAsync<EmailMessageDetailDto>($"api/settings/email/outbox/{auth.Id}");
        Assert.DoesNotContain("sign-in code is", detail.Body);           // the code itself stays out of the log
        Assert.NotEqual(Guid.Empty, auth.Id);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

/// <summary>A minimal SMTP listener on the loopback interface: accepts EHLO, AUTH (PLAIN or LOGIN), MAIL, RCPT, DATA and QUIT and keeps what it received.</summary>
internal sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _messages = [];
    private readonly List<string> _commands = [];
    private Task? _loop;

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public IReadOnlyList<string> Messages { get { lock (_messages) return _messages.ToList(); } }
    public IReadOnlyList<string> Commands { get { lock (_commands) return _commands.ToList(); } }

    public void Start()
    {
        _listener.Start();
        _loop = Task.Run(AcceptAsync);
    }

    private async Task AcceptAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { return; }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
        using var writer = new StreamWriter(stream, Encoding.ASCII, 4096, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 fake.test ESMTP ready");
        var data = new StringBuilder();
        var inData = false;
        while (await reader.ReadLineAsync() is { } line)
        {
            if (inData)
            {
                if (line == ".")
                {
                    inData = false;
                    lock (_messages) _messages.Add(data.ToString());
                    data.Clear();
                    await writer.WriteLineAsync("250 OK queued");
                }
                else data.AppendLine(line.StartsWith("..") ? line[1..] : line);
                continue;
            }
            lock (_commands) _commands.Add(line);
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (parts.Length == 0 ? "" : parts[0].ToUpperInvariant())
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-fake.test");
                    await writer.WriteLineAsync("250-AUTH PLAIN LOGIN");
                    await writer.WriteLineAsync("250 OK");
                    break;
                case "HELO": await writer.WriteLineAsync("250 fake.test"); break;
                case "AUTH":
                    if (parts.Length > 1 && parts[1].Equals("LOGIN", StringComparison.OrdinalIgnoreCase))
                    {
                        if (parts.Length == 2) { await writer.WriteLineAsync("334 VXNlcm5hbWU6"); await reader.ReadLineAsync(); }
                        await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                        await reader.ReadLineAsync();
                    }
                    else if (parts.Length == 2) { await writer.WriteLineAsync("334 "); await reader.ReadLineAsync(); }
                    await writer.WriteLineAsync("235 Authentication succeeded");
                    break;
                case "MAIL": case "RCPT": case "RSET": case "NOOP": await writer.WriteLineAsync("250 OK"); break;
                case "DATA": inData = true; await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>"); break;
                case "QUIT": await writer.WriteLineAsync("221 Bye"); return;
                default: await writer.WriteLineAsync("500 Unknown command"); break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        if (_loop is not null) { try { await _loop; } catch (Exception) { /* shutting down */ } }
        _cts.Dispose();
    }
}
