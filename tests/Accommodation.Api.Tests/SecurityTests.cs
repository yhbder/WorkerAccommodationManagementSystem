using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Auth;

namespace Accommodation.Api.Tests;

/// <summary>
/// Production sign-in rules: the e-mailed MFA code is enforced with an attempt limit, an account past its validity
/// date cannot refresh, and the password-reset mail carries a one-time link that also signs every session out.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SecurityTests(ApiFactory factory)
{
    private string MailDir => Path.Combine(factory.AttachmentsRoot, "mail");

    [Fact]
    public async Task Wrong_mfa_codes_are_limited_and_a_fresh_sign_in_issues_a_new_code()
    {
        var http = factory.CreateClient();
        var challenge = await http.LoginAsync(TestUsers.Admin);
        var real = factory.LatestMfaCode(TestUsers.Admin.Email);
        var wrong = real == "111111" ? "222222" : "111111";

        for (var i = 0; i < 5; i++)
        {
            using var attempt = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(challenge.MfaToken!, wrong), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }
        // The fifth failure burned the code: even the right one is refused now.
        using var burned = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(challenge.MfaToken!, real), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, burned.StatusCode);
        Assert.Equal("Code expired", (await burned.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(ApiTestClient.Json))!.Title);

        // A new sign-in mails a new code, and the old code no longer works for the new challenge.
        var again = await http.LoginAsync(TestUsers.Admin);
        var fresh = factory.LatestMfaCode(TestUsers.Admin.Email);
        if (fresh != real)
        {
            using var stale = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(again.MfaToken!, real), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        }
        using var ok = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(again.MfaToken!, fresh), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task An_expired_account_cannot_refresh_its_token()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var users = await admin.GetAsync<Accommodation.Contracts.Common.PagedResult<UserDto>>($"api/admin/users?search={TestUsers.Noor.EmployeeNumber}");
        var noor = users.Items.Single(u => u.EmployeeNumber == TestUsers.Noor.EmployeeNumber);

        var http = factory.CreateClient();
        var login = await http.LoginAsync(TestUsers.Noor);
        Assert.NotNull(login.RefreshToken);

        try
        {
            using var expire = await admin.PutAsJsonAsync($"api/admin/users/{noor.Id}",
                new UpdateUserRequest(noor.Email, noor.FullName, noor.Phone, noor.MfaRequired, DateTimeOffset.UtcNow.AddMinutes(-1), noor.EmailNotifications), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, expire.StatusCode);

            using var refresh = await http.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(login.RefreshToken!), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
            using var relogin = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(TestUsers.Noor.EmployeeNumber, TestUsers.Noor.Password, "tests"), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Forbidden, relogin.StatusCode);
        }
        finally
        {
            using var restore = await admin.PutAsJsonAsync($"api/admin/users/{noor.Id}",
                new UpdateUserRequest(noor.Email, noor.FullName, noor.Phone, noor.MfaRequired, null, noor.EmailNotifications), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        }
    }

    [Fact]
    public async Task Password_reset_mails_a_one_time_link_that_changes_the_password_and_signs_sessions_out()
    {
        var http = factory.CreateClient();
        var before = await http.LoginAsync(TestUsers.Sami);                     // a session that must die with the reset

        using var unknown = await http.PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest("nobody@test.local"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);                    // no enumeration
        using var requested = await http.PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest(TestUsers.Sami.Email), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, requested.StatusCode);

        var mail = Directory.EnumerateFiles(MailDir, "*.eml").Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => File.ReadAllText(f.FullName).Replace("\r\n ", "").Replace("\r\n\t", "").Replace("=\r\n", "").Replace("=3D", "="))   // header folding and quoted-printable
            .First(t => t.Contains(TestUsers.Sami.Email, StringComparison.OrdinalIgnoreCase) && t.Contains("Reset your"));
        var link = Regex.Match(mail, @"https://web\.test\.local/reset-password\?token=([A-Za-z0-9%_\-\.]+)");
        Assert.True(link.Success, mail);
        var token = Uri.UnescapeDataString(link.Groups[1].Value);

        using var weak = await http.PostAsJsonAsync("api/auth/reset-password", new ResetPasswordRequest(token, "short"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        var newPassword = $"Reset-Pass-{Random.Shared.Next(1000, 9999)}";
        using var reset = await http.PostAsJsonAsync("api/auth/reset-password", new ResetPasswordRequest(token, newPassword), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var reused = await http.PostAsJsonAsync("api/auth/reset-password", new ResetPasswordRequest(token, newPassword + "x"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);              // one-time

        using var oldSession = await http.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(before.RefreshToken!), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, oldSession.StatusCode);
        using var oldPassword = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(TestUsers.Sami.EmployeeNumber, TestUsers.Sami.Password, "tests"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        var withNew = await http.LoginAsync(TestUsers.Sami, newPassword);
        Assert.NotNull(withNew.AccessToken);

        // Put the test password back so the rest of the suite can sign Sami in.
        var admin = await factory.AsAsync(TestUsers.Admin);
        var sami = (await admin.GetAsync<Accommodation.Contracts.Common.PagedResult<UserDto>>($"api/admin/users?search={TestUsers.Sami.EmployeeNumber}")).Items.Single(u => u.EmployeeNumber == TestUsers.Sami.EmployeeNumber);
        using var restore = await admin.PutAsJsonAsync($"api/admin/users/{sami.Id}/password", new SetPasswordRequest(TestUsers.Sami.Password), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, restore.StatusCode);
    }
}
