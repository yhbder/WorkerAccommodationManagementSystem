namespace Accommodation.Api.Auth;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "Accommodation.Api";
    public string Audience { get; set; } = "Accommodation.Clients";
    /// <summary>HS256 signing key; at least 32 characters. Development value lives in appsettings.Development.json.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 30;
    public int MfaTokenMinutes { get; set; } = 5;
}
