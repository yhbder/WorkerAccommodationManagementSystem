using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Accommodation.Api.Auth;

/// <summary>Everything the user's token needs: roles, permissions, building codes.</summary>
public sealed record UserAccess(
    AppUser User,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> Buildings,
    bool CanViewSensitive);

public sealed class TokenService(AppDbContext db, IOptions<JwtOptions> options, TimeProvider clock)
{
    private const string MfaPurpose = "mfa";
    private readonly JwtOptions _opt = options.Value;
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    public SymmetricSecurityKey SigningKey => new(Encoding.UTF8.GetBytes(_opt.SigningKey));

    public async Task<UserAccess> LoadAccessAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.Roles).ThenInclude(r => r.Role).ThenInclude(r => r.Permissions).ThenInclude(p => p.Permission)
            .Include(u => u.Buildings).ThenInclude(b => b.Building)
            .AsSplitQuery()
            .FirstAsync(u => u.Id == userId, ct);
        return BuildAccess(user);
    }

    public static UserAccess BuildAccess(AppUser user)
    {
        var roles = user.Roles.Select(r => r.Role.Name).Distinct().OrderBy(r => r).ToList();
        var permissions = user.Roles.Any(r => r.Role.GrantsAllPermissions)
            ? [AppClaimTypes.Wildcard]
            : user.Roles.SelectMany(r => r.Role.Permissions).Select(p => p.Permission.Name).Distinct().OrderBy(p => p).ToList();
        var buildings = user.AllBuildings
            ? [AppClaimTypes.Wildcard]
            : user.Buildings.Select(b => b.Building.Code).Distinct().OrderBy(b => b).ToList();
        var sensitive = permissions.Contains(AppClaimTypes.Wildcard) || permissions.Contains(Features.WorkersViewSensitive);
        return new UserAccess(user, roles, permissions, buildings, sensitive);
    }

    /// <summary>Issues an access token plus a new refresh token (persisted hashed) for the user.</summary>
    public async Task<LoginResponse> IssueAsync(UserAccess access, string? device, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(_opt.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [AppClaimTypes.Subject] = access.User.Id.ToString(),
            [AppClaimTypes.Name] = access.User.FullName,
            ["email"] = access.User.Email,
            ["employee"] = access.User.EmployeeNumber,
            [AppClaimTypes.Role] = access.Roles.ToArray(),              // always a JSON array
            [AppClaimTypes.Permission] = access.Permissions.ToArray(),
            [AppClaimTypes.Building] = access.Buildings.ToArray(),
            [AppClaimTypes.Sensitive] = access.CanViewSensitive ? "true" : "false",
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N")
        };

        var jwt = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _opt.Issuer,
            Audience = _opt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256)
        });

        var refreshClear = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = access.User.Id,
            TokenHash = Hash(refreshClear),
            Device = device?.Length > 200 ? device[..200] : device,
            CreatedAt = now,
            ExpiresAt = now.AddDays(_opt.RefreshTokenDays)
        });
        await db.SaveChangesAsync(ct);

        return new LoginResponse(false, null, jwt, refreshClear, expires);
    }

    /// <summary>Rotates a refresh token: the presented one is revoked and a fresh pair is issued.</summary>
    public async Task<LoginResponse?> RefreshAsync(string refreshClear, string? device, CancellationToken ct)
    {
        var hash = Hash(refreshClear);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || !token.IsActive) return null;

        var access = await LoadAccessAsync(token.UserId, ct);
        if (!access.User.IsActive) return null;
        // Same rule as sign-in: an account past its validity date stops at the next refresh, not at the refresh token's own expiry.
        if (access.User.ValidUntil is { } until && until < clock.GetUtcNow()) return null;

        var response = await IssueAsync(access, device ?? token.Device, ct);
        token.RevokedAt = clock.GetUtcNow();
        token.ReplacedByTokenHash = Hash(response.RefreshToken!);
        await db.SaveChangesAsync(ct);
        return response;
    }

    /// <summary>Revokes the token and returns the owning user id (null when the token is unknown or already revoked).</summary>
    public async Task<Guid?> RevokeAsync(string refreshClear, CancellationToken ct)
    {
        var hash = Hash(refreshClear);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || token.RevokedAt is not null) return null;
        token.RevokedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return token.UserId;
    }

    /// <summary>Short-lived token proving the password step succeeded; exchanged with a code at api/auth/mfa.</summary>
    public string CreateMfaToken(Guid userId)
    {
        var now = clock.GetUtcNow();
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _opt.Issuer,
            Audience = MfaPurpose,
            IssuedAt = now.UtcDateTime,
            Expires = now.AddMinutes(_opt.MfaTokenMinutes).UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                [AppClaimTypes.Subject] = userId.ToString(),
                ["purpose"] = MfaPurpose,
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N")
            },
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256)
        });
    }

    public async Task<Guid?> ValidateMfaTokenAsync(string mfaToken)
    {
        var result = await _handler.ValidateTokenAsync(mfaToken, new TokenValidationParameters
        {
            ValidIssuer = _opt.Issuer,
            ValidAudience = MfaPurpose,
            IssuerSigningKey = SigningKey,
            ClockSkew = TimeSpan.FromSeconds(30)
        });
        if (!result.IsValid) return null;
        if (!result.Claims.TryGetValue("purpose", out var purpose) || purpose as string != MfaPurpose) return null;
        return result.Claims.TryGetValue(AppClaimTypes.Subject, out var sub) && Guid.TryParse(sub?.ToString(), out var id) ? id : null;
    }

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
