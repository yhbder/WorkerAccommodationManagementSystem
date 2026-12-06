namespace Accommodation.Api.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "Accommodation.Api";
    public string Audience { get; set; } = "Accommodation.Clients";
    private string _signingKey = "";

    /// <summary>HS256 signing key, at least 32 characters, supplied through user secrets or environment. Whitespace and
    /// line endings are trimmed so a value piped into <c>dotnet user-secrets set</c> with CRLF still matches.</summary>
    public string SigningKey { get => _signingKey; set => _signingKey = value?.Trim() ?? ""; }
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 30;
    public int MfaTokenMinutes { get; set; } = 5;
}
