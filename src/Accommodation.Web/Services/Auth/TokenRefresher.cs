using System.Collections.Concurrent;
using System.Net.Http.Json;
using Accommodation.Contracts.Auth;
using Accommodation.Web.Services.Api;

namespace Accommodation.Web.Services.Auth;

/// <summary>
/// Rotates a session's refresh token at the API. One refresh per session at a time: concurrent
/// 401s from several components share the result instead of racing (the API revokes a used token).
/// </summary>
public sealed class TokenRefresher(TokenSessionStore store, IHttpClientFactory http, ILogger<TokenRefresher> log)
{
    public const string PlainClientName = "api-plain";
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    /// <summary>Returns the access token to use, or null when the session cannot be refreshed (it is then removed).</summary>
    public async Task<string?> RefreshAsync(string sid, string? accessUsed, CancellationToken ct)
    {
        var gate = _locks.GetOrAdd(sid, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var session = store.Get(sid);
            if (session is null) return null;
            if (accessUsed is not null && session.AccessToken != accessUsed) return session.AccessToken;   // another request already refreshed

            using var resp = await http.CreateClient(PlainClientName)
                .PostAsJsonAsync("api/auth/refresh", new RefreshRequest(session.RefreshToken), ApiJson.Options, ct);
            if (!resp.IsSuccessStatusCode)
            {
                log.LogInformation("Refresh failed with {Status}; dropping the session", (int)resp.StatusCode);
                store.Remove(sid);
                return null;
            }
            var body = await resp.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options, ct);
            if (body?.AccessToken is null || body.RefreshToken is null) { store.Remove(sid); return null; }

            session.AccessToken = body.AccessToken;
            session.RefreshToken = body.RefreshToken;
            session.AccessExpiresAt = body.ExpiresAt;
            return session.AccessToken;
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning(ex, "API unreachable during token refresh");
            return null;
        }
        finally
        {
            gate.Release();
            if (!store.Exists(sid)) _locks.TryRemove(sid, out _);
        }
    }
}
