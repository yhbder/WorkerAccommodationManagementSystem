using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace Accommodation.Web.Services.Auth;

/// <summary>
/// The circuit starts with the cookie principal (JWT claims + "sid"). Every couple of minutes this checks
/// that the server-side session behind the cookie still exists, so a sign-out in another tab, an idle
/// timeout or an app restart turns the circuit anonymous and the router bounces to /login.
/// </summary>
public sealed class WebAuthStateProvider(ILoggerFactory loggerFactory, TokenSessionStore store)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(2);

    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken ct)
    {
        var sid = authenticationState.User.FindFirst(TokenSessionStore.SessionClaim)?.Value;
        return Task.FromResult(store.Exists(sid));
    }
}
