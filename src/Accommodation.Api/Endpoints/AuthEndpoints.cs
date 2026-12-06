using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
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
        TimeProvider clock, ILogger<TokenService> log, CancellationToken ct)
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
            return Results.Problem(title: "Invalid credentials", statusCode: StatusCodes.Status401Unauthorized);
        }
        if (!user.IsActive)
            return Results.Problem(title: "Account suspended", statusCode: StatusCodes.Status423Locked);
        if (user.ValidUntil is { } until && until < clock.GetUtcNow())
            return Results.Problem(title: "Account expired", statusCode: StatusCodes.Status403Forbidden);

        if (user.MfaRequired)
            return Results.Ok(new LoginResponse(true, tokens.CreateMfaToken(user.Id), null, null, null));

        user.LastLoginAt = clock.GetUtcNow();
        var response = await tokens.IssueAsync(TokenService.BuildAccess(user), request.Device, ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> MfaAsync(MfaRequest request, TokenService tokens, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (request.Code is not { Length: 6 } || !request.Code.All(char.IsAsciiDigit))
            return Results.Problem(title: "Invalid code", statusCode: StatusCodes.Status401Unauthorized);

        var userId = await tokens.ValidateMfaTokenAsync(request.MfaToken ?? "");
        if (userId is null)
            return Results.Problem(title: "MFA challenge expired", statusCode: StatusCodes.Status401Unauthorized);

        var access = await tokens.LoadAccessAsync(userId.Value, ct);
        if (!access.User.IsActive)
            return Results.Problem(title: "Account suspended", statusCode: StatusCodes.Status423Locked);

        access.User.LastLoginAt = clock.GetUtcNow();
        return Results.Ok(await tokens.IssueAsync(access, null, ct));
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

    private static async Task<IResult> LogoutAsync(LogoutRequest? request, TokenService tokens, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request?.RefreshToken))
            await tokens.RevokeAsync(request.RefreshToken, ct);
        return Results.NoContent();
    }

    private static IResult ForgotPasswordAsync(ForgotPasswordRequest request, ILogger<TokenService> log)
    {
        log.LogInformation("Password reset requested for {Email} (mail delivery not configured)", request.Email);
        return Results.Ok();
    }
}
