using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts.Auth;
using Accommodation.Web.Services.Api;

namespace Accommodation.Web.Services.Auth;

/// <summary>Outcome of a sign-in step. Ticket is exchanged for the cookie at /auth/establish.</summary>
public sealed record LoginResult(bool Succeeded, string? Ticket = null, bool MfaRequired = false, string? MfaToken = null, string? ErrorKey = null);

/// <summary>
/// Thin client over the API's auth endpoints for the interactive login page. The API owns lockout,
/// suspension, expiry and MFA; this class only reacts to status codes and parks the tokens server side.
/// </summary>
public sealed class AccountService(IHttpClientFactory http, TokenSessionStore store, ILogger<AccountService> log)
{
    public async Task<LoginResult> LoginAsync(string user, string password, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.CreateClient(TokenRefresher.PlainClientName)
                .PostAsJsonAsync("api/auth/login", new LoginRequest(user, password, "Web"), ApiJson.Options, ct);
            switch (resp.StatusCode)
            {
                case HttpStatusCode.Unauthorized: return new(false, ErrorKey: "Login.InvalidCredentials");
                case HttpStatusCode.Locked: return new(false, ErrorKey: await IsLockoutAsync(resp, ct) ? "Login.AccountLocked" : "Login.AccountSuspended");
                case HttpStatusCode.Forbidden: return new(false, ErrorKey: "Login.AccountExpired");
                case HttpStatusCode.TooManyRequests: return new(false, ErrorKey: "Login.TooManyAttempts");
            }
            if (!resp.IsSuccessStatusCode) return new(false, ErrorKey: "Login.ServerError");

            var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options, ct);
            if (body is null) return new(false, ErrorKey: "Login.ServerError");
            if (body.MfaRequired) return new(false, MfaRequired: true, MfaToken: body.MfaToken);
            return Park(body);
        }
        catch (HttpRequestException ex) { log.LogWarning(ex, "API unreachable during sign-in"); return new(false, ErrorKey: "Login.NoConnection"); }
        catch (TaskCanceledException) { return new(false, ErrorKey: "Login.NoConnection"); }
    }

    public async Task<LoginResult> CompleteMfaAsync(string mfaToken, string code, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.CreateClient(TokenRefresher.PlainClientName)
                .PostAsJsonAsync("api/auth/mfa", new MfaRequest(mfaToken, code), ApiJson.Options, ct);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests) return new(false, ErrorKey: "Login.TooManyAttempts");
            if (!resp.IsSuccessStatusCode) return new(false, ErrorKey: "Login.InvalidCode");
            var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options, ct);
            if (body?.AccessToken is null) return new(false, ErrorKey: "Login.ServerError");
            return Park(body);
        }
        catch (HttpRequestException) { return new(false, ErrorKey: "Login.NoConnection"); }
        catch (TaskCanceledException) { return new(false, ErrorKey: "Login.NoConnection"); }
    }

    /// <summary>423 is "suspended" unless the problem body flags a temporary lockout after wrong passwords.</summary>
    private static async Task<bool> IsLockoutAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return doc.RootElement.TryGetProperty("locked", out var locked) && locked.ValueKind == System.Text.Json.JsonValueKind.True;
        }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>Consumes the mailed reset token. Returns null on success or an error key.</summary>
    public async Task<string?> ResetPasswordAsync(string token, string newPassword, CancellationToken ct = default)
    {
        try
        {
            using var resp = await http.CreateClient(TokenRefresher.PlainClientName)
                .PostAsJsonAsync("api/auth/reset-password", new ResetPasswordRequest(token, newPassword), ApiJson.Options, ct);
            if (resp.IsSuccessStatusCode) return null;
            if (resp.StatusCode != HttpStatusCode.BadRequest) return "Login.ServerError";
            // 400 is either a bad/expired token or a password that fails the policy; tell the user which.
            try
            {
                var problem = await resp.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(cancellationToken: ct);
                if (problem.TryGetProperty("errors", out var errors) && errors.TryGetProperty("NewPassword", out _)) return "Reset.PasswordPolicy";
            }
            catch (System.Text.Json.JsonException) { }
            return "Reset.InvalidLink";
        }
        catch (HttpRequestException) { return "Login.NoConnection"; }
    }

    public async Task RequestPasswordResetAsync(string email)
    {
        try
        {
            using var _ = await http.CreateClient(TokenRefresher.PlainClientName)
                .PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest(email), ApiJson.Options);
        }
        catch (HttpRequestException) { /* neutral UX either way: no account enumeration */ }
    }

    /// <summary>Revokes the refresh token at the API (best effort) and forgets the session.</summary>
    public async Task RevokeAsync(string? sid)
    {
        var session = store.Remove(sid);
        if (session is null) return;
        try
        {
            using var _ = await http.CreateClient(TokenRefresher.PlainClientName)
                .PostAsJsonAsync("api/auth/logout", new LogoutRequest(session.RefreshToken), ApiJson.Options);
        }
        catch (HttpRequestException) { /* the API revokes on its side when it can */ }
    }

    private LoginResult Park(LoginResponse body)
    {
        var session = new TokenSession
        {
            AccessToken = body.AccessToken!,
            RefreshToken = body.RefreshToken!,
            AccessExpiresAt = body.ExpiresAt
        };
        return new(true, Ticket: store.CreateTicket(session));
    }
}
