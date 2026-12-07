using System.Security.Claims;
using System.Text.Json;
using Accommodation.Contracts;

namespace Accommodation.Web.Services.Auth;

/// <summary>
/// Reads the access token's payload into claims (sub, name, role[], permission[], building[], ...).
/// The web server does not validate the signature: the API validates on every call. The payload is
/// only this app's view of who is signed in and what the UI may show.
/// </summary>
public static class JwtClaims
{
    public const string AuthenticationType = "jwt";

    public static IReadOnlyList<Claim> Read(string jwt)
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
                foreach (var v in prop.Value.EnumerateArray()) claims.Add(new Claim(prop.Name, v.ToString()));
            else
                claims.Add(new Claim(prop.Name, prop.Value.ToString()));
        }

        var sub = claims.FirstOrDefault(c => c.Type == AppClaimTypes.Subject)?.Value;
        if (sub is not null) claims.Add(new Claim(ClaimTypes.NameIdentifier, sub));
        return claims;
    }

    public static ClaimsPrincipal ToPrincipal(IEnumerable<Claim> claims) =>
        new(new ClaimsIdentity(claims, AuthenticationType, nameType: AppClaimTypes.Name, roleType: AppClaimTypes.Role));
}
