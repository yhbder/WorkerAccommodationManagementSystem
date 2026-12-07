using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/auth").WithTags("Auth").AllowAnonymous();

        g.MapPost("login", LoginAsync).WithSummary("Sign in with e-mail or employee number + password.");
        g.MapPost("mfa", MfaAsync).WithSummary("Complete the MFA challenge (any 6-digit code is accepted in this phase).");
        g.MapPost("refresh", RefreshAsync).WithSummary("Rotate the refresh token and get a new access token.");
        g.MapPost("logout", LogoutAsync).WithSummary("Revoke the refresh token.");
        g.MapPost("forgot-password", ForgotPasswordAsync).WithSummary("Always 200: no account enumeration. Password reset mail is not wired yet.");
        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, AppDbContext db, TokenService tokens, IPasswordHasher<AppUser> hasher,
        TimeProvider clock, AuditLog audit, ILogger<TokenService> log, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.User) || string.IsNullOrEmpty(request.Password))
            return Results.Problem(title: "Invalid credentials", statusCode: StatusCodes.Status401Unauthorized);

        var id = request.User.Trim();
        var user = await db.Users
            .Include(u => u.Roles).ThenInclude(r => r.Role).ThenInclude(r => r.Permissions).ThenInclude(p => p.Permission)
            .Include(u => u.Buildings).ThenInclude(b => b.Building)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.Email == id || u.EmployeeNumber == id, ct);

        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            log.LogInformation("Failed sign-in for {User}", id);
            await audit.RecordAsync(AuditLog.LoginFailed, user?.Id, new { user = id, reason = "InvalidCredentials", device = request.Device }, ct: ct);
            return Results.Problem(title: "Invalid credentials", statusCode: StatusCodes.Status401Unauthorized);
        }
        if (!user.IsActive)
        {
            await audit.RecordAsync(AuditLog.LoginFailed, user.Id, new { user = id, reason = "Suspended", device = request.Device }, ct: ct);
            return Results.Problem(title: "Account suspended", statusCode: StatusCodes.Status423Locked);
        }
        if (user.ValidUntil is { } until && until < clock.GetUtcNow())
        {
            await audit.RecordAsync(AuditLog.LoginFailed, user.Id, new { user = id, reason = "Expired", device = request.Device }, ct: ct);
            return Results.Problem(title: "Account expired", statusCode: StatusCodes.Status403Forbidden);
        }

        if (user.MfaRequired)
        {
            await audit.RecordAsync(AuditLog.MfaChallenged, user.Id, new { device = request.Device }, actor: user, ct: ct);
            return Results.Ok(new LoginResponse(true, tokens.CreateMfaToken(user.Id), null, null, null));
        }

        user.LastLoginAt = clock.GetUtcNow();
        var response = await tokens.IssueAsync(TokenService.BuildAccess(user), request.Device, ct);
        await audit.RecordAsync(AuditLog.Login, user.Id, new { device = request.Device, mfa = false }, actor: user, ct: ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> MfaAsync(MfaRequest request, TokenService tokens, AppDbContext db, TimeProvider clock, AuditLog audit, CancellationToken ct)
    {
        var userId = await tokens.ValidateMfaTokenAsync(request.MfaToken ?? "");
        if (request.Code is not { Length: 6 } || !request.Code.All(char.IsAsciiDigit))
        {
            await audit.RecordAsync(AuditLog.MfaFailed, userId, new { reason = "InvalidCode" }, ct: ct);
            return Results.Problem(title: "Invalid code", statusCode: StatusCodes.Status401Unauthorized);
        }
        if (userId is null)
        {
            await audit.RecordAsync(AuditLog.MfaFailed, null, new { reason = "ChallengeExpired" }, ct: ct);
            return Results.Problem(title: "MFA challenge expired", statusCode: StatusCodes.Status401Unauthorized);
        }

        var access = await tokens.LoadAccessAsync(userId.Value, ct);
        if (!access.User.IsActive)
        {
            await audit.RecordAsync(AuditLog.LoginFailed, access.User.Id, new { reason = "Suspended", mfa = true }, ct: ct);
            return Results.Problem(title: "Account suspended", statusCode: StatusCodes.Status423Locked);
        }

        access.User.LastLoginAt = clock.GetUtcNow();
        var response = await tokens.IssueAsync(access, null, ct);
        await audit.RecordAsync(AuditLog.Login, access.User.Id, new { mfa = true }, actor: access.User, ct: ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> RefreshAsync(RefreshRequest request, TokenService tokens, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return Results.Problem(title: "Refresh token required", statusCode: StatusCodes.Status401Unauthorized);
        var response = await tokens.RefreshAsync(request.RefreshToken, null, ct);
        return response is null
            ? Results.Problem(title: "Refresh token invalid or expired", statusCode: StatusCodes.Status401Unauthorized)
            : Results.Ok(response);
    }

    private static async Task<IResult> LogoutAsync(LogoutRequest? request, TokenService tokens, AppDbContext db, AuditLog audit, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request?.RefreshToken))
        {
            var userId = await tokens.RevokeAsync(request.RefreshToken, ct);
            if (userId is { } id)
            {
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
                await audit.RecordAsync(AuditLog.Logout, id, null, actor: user, ct: ct);
            }
        }
        return Results.NoContent();
    }

    private static IResult ForgotPasswordAsync(ForgotPasswordRequest request, ILogger<TokenService> log)
    {
        log.LogInformation("Password reset requested for {Email} (mail delivery not configured)", request.Email);
        return Results.Ok();
    }
}
