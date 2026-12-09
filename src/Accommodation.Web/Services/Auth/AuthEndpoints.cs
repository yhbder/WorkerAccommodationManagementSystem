using System.Globalization;
using System.Security.Claims;
using Accommodation.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Localization;

namespace Accommodation.Web.Services.Auth;

/// <summary>
/// The few HTTP endpoints an interactive Blazor Server app still needs: cookies can only be written on a
/// real HTTP response, so sign-in, sign-out and the culture switch end in a full navigation to these.
/// </summary>
public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapWebAuth(this IEndpointRouteBuilder app)
    {
        app.MapGet("/auth/establish", EstablishAsync).AllowAnonymous();
        app.MapGet("/auth/logout", LogoutAsync).AllowAnonymous();
        app.MapGet("/culture/set", SetCulture).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> EstablishAsync(string? ticket, string? returnUrl, HttpContext http, TokenSessionStore store)
    {
        if (!await TrySignInAsync(ticket, http, store)) return Results.Redirect("/login?expired=1");
        return Results.LocalRedirect(SafeLocal(returnUrl));
    }

    /// <summary>Consumes the one-time ticket and writes the session cookie; false when the ticket is unknown or expired.</summary>
    private static async Task<bool> TrySignInAsync(string? ticket, HttpContext http, TokenSessionStore store)
    {
        var sid = ticket is null ? null : store.Establish(ticket);
        if (sid is null) return false;

        var session = store.Get(sid)!;
        var claims = JwtClaims.Read(session.AccessToken).ToList();
        claims.Add(new Claim(TokenSessionStore.SessionClaim, sid));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme,
            AppClaimTypes.Name, AppClaimTypes.Role));

        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { IsPersistent = false, AllowRefresh = true });
        return true;
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, AccountService account)
    {
        await account.RevokeAsync(http.User.FindFirst(TokenSessionStore.SessionClaim)?.Value);
        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Redirect("/login");
    }

    private static async Task<IResult> SetCulture(string? culture, string? returnUrl, string? ticket, HttpContext http, TokenSessionStore store)
    {
        var wanted = Localization.Supported.FirstOrDefault(c => string.Equals(c.Name, culture, StringComparison.OrdinalIgnoreCase));
        if (wanted is not null)
            http.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(wanted)),
                new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax });

        // The reload that follows authenticates from the browser's cookie, which may no longer be this instance's
        // (cookies ignore the port, so another local instance or an earlier process overwrote it) while the circuit
        // that asked for the switch still holds a valid session. Its one-time ticket re-issues the cookie here so the
        // switch never ends on /login; a stale ticket just leaves the current cookie as it is.
        if (ticket is not null) await TrySignInAsync(ticket, http, store);
        return Results.LocalRedirect(SafeLocal(returnUrl));
    }

    /// <summary>Only same-site relative paths are followed; anything else goes home.</summary>
    public static string SafeLocal(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : "/";
}

public static class Localization
{
    public static readonly CultureInfo[] Supported = [new("en"), new("ar")];
    public const string HijriCookie = "cpc.hijri";
}
