using System.Security.Claims;
using System.Text.Json;
using Accommodation.Contracts;
using Microsoft.AspNetCore.Components.Authorization;

namespace Accommodation.Mobile.Services.Auth;

/// <summary>
/// Builds the ClaimsPrincipal from the access token's payload and rehydrates it on launch.
/// The device does not validate the signature: the API validates on every call. The payload
/// is only the UI's view of who is signed in and what they may see.
/// </summary>
public sealed class MauiAuthStateProvider : AuthenticationStateProvider, IDisposable
{
    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());
    private readonly AuthSession _session;

    public MauiAuthStateProvider(AuthSession session)
    {
        _session = session;
        _session.Changed += OnSessionChanged;
    }

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var jwt = await _session.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(jwt)) return new AuthenticationState(Anonymous);
        try { return new AuthenticationState(PrincipalFromJwt(jwt)); }
        catch { _session.SignOut(); return new AuthenticationState(Anonymous); }
    }

    private void OnSessionChanged() => NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());

    public static ClaimsPrincipal PrincipalFromJwt(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2) throw new FormatException("Not a JWT.");
        var payload = parts[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');

        using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
        var claims = new List<Claim>();
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in prop.Value.EnumerateArray())
                    claims.Add(new Claim(prop.Name, v.ToString()));
            }
            else
            {
                claims.Add(new Claim(prop.Name, prop.Value.ToString()));
            }
        }

        // Map the compact JWT names onto the types Blazor's <AuthorizeView> / Identity.Name look for.
        var sub = claims.FirstOrDefault(c => c.Type == AppClaimTypes.Subject)?.Value;
        if (sub is not null) claims.Add(new Claim(ClaimTypes.NameIdentifier, sub));

        var identity = new ClaimsIdentity(claims, authenticationType: "jwt",
            nameType: AppClaimTypes.Name, roleType: AppClaimTypes.Role);
        return new ClaimsPrincipal(identity);
    }

    public void Dispose() => _session.Changed -= OnSessionChanged;
}
