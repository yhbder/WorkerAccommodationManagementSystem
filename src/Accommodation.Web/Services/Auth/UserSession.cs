using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace Accommodation.Web.Services.Auth;

/// <summary>
/// Per-circuit view of the signed-in browser session: the session id from the cookie principal and the
/// tokens behind it. Everything that needs the bearer token (the HTTP handler, sign-out) goes through here.
/// </summary>
public sealed class UserSession(AuthenticationStateProvider auth, TokenSessionStore store)
{
    private string? _sid;
    private bool _resolved;

    public async ValueTask<string?> GetSessionIdAsync()
    {
        if (_resolved) return _sid;
        var state = await auth.GetAuthenticationStateAsync();
        _sid = state.User.FindFirst(TokenSessionStore.SessionClaim)?.Value;
        _resolved = true;
        return _sid;
    }

    public async ValueTask<TokenSession?> GetTokensAsync() => store.Get(await GetSessionIdAsync());

    public async ValueTask<string?> GetAccessTokenAsync() => (await GetTokensAsync())?.AccessToken;

    public async ValueTask<ClaimsPrincipal> GetUserAsync() => (await auth.GetAuthenticationStateAsync()).User;
}
