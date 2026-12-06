using System.Net;
using Accommodation.Contracts.Auth;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Auth;

public sealed record LoginResult(bool Succeeded, bool MfaRequired = false, string? MfaToken = null, string? ErrorKey = null);

public interface IAccountService
{
    Task<LoginResult> LoginAsync(string user, string password);
    Task<LoginResult> CompleteMfaAsync(string mfaToken, string code);
    Task RequestPasswordResetAsync(string email);
    Task LogoutAsync();
}

/// <summary>
/// Thin client over the API's auth endpoints. The API owns lockout, suspension, expiry,
/// MFA enrollment and login auditing; this class only reacts to status codes.
/// </summary>
public sealed class ApiAccountService(IHttpClientFactory http, AuthSession session) : IAccountService
{
    public const string AuthClientName = "auth";

    public async Task<LoginResult> LoginAsync(string user, string password)
    {
        try
        {
            var client = http.CreateClient(AuthClientName);
            using var resp = await client.PostAsJsonAsync("api/auth/login",
                new LoginRequest(user, password, DeviceInfo.Current.Name), ApiJson.Options);

            switch (resp.StatusCode)
            {
                case HttpStatusCode.Unauthorized: return new(false, ErrorKey: "Login.InvalidCredentials");
                case HttpStatusCode.Locked:       return new(false, ErrorKey: "Login.AccountSuspended");
                case HttpStatusCode.Forbidden:    return new(false, ErrorKey: "Login.AccountExpired");
            }
            if (!resp.IsSuccessStatusCode) return new(false, ErrorKey: "Login.ServerError");

            var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
            if (body is null) return new(false, ErrorKey: "Login.ServerError");
            if (body.MfaRequired) return new(false, MfaRequired: true, MfaToken: body.MfaToken);

            await session.SignInAsync(body.AccessToken!, body.RefreshToken!);
            return new(true);
        }
        catch (HttpRequestException) { return new(false, ErrorKey: "Login.NoConnection"); }
        catch (TaskCanceledException) { return new(false, ErrorKey: "Login.NoConnection"); }
    }

    public async Task<LoginResult> CompleteMfaAsync(string mfaToken, string code)
    {
        try
        {
            var client = http.CreateClient(AuthClientName);
            using var resp = await client.PostAsJsonAsync("api/auth/mfa", new MfaRequest(mfaToken, code), ApiJson.Options);
            if (!resp.IsSuccessStatusCode) return new(false, ErrorKey: "Login.InvalidCode");

            var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
            if (body?.AccessToken is null) return new(false, ErrorKey: "Login.ServerError");

            await session.SignInAsync(body.AccessToken, body.RefreshToken!);
            return new(true);
        }
        catch (HttpRequestException) { return new(false, ErrorKey: "Login.NoConnection"); }
    }

    public async Task RequestPasswordResetAsync(string email)
    {
        try
        {
            using var _ = await http.CreateClient(AuthClientName)
                .PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest(email), ApiJson.Options);
        }
        catch (HttpRequestException) { /* neutral UX either way: no account enumeration */ }
    }

    public async Task LogoutAsync()
    {
        try
        {
            var refresh = await session.GetRefreshTokenAsync();
            using var _ = await http.CreateClient(AuthClientName)
                .PostAsJsonAsync("api/auth/logout", new LogoutRequest(refresh), ApiJson.Options);
        }
        catch { /* best effort: the server revokes on its side when it can */ }
        finally { session.SignOut(); }
    }
}
