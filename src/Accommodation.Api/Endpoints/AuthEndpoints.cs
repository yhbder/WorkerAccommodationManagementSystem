using System.Security.Cryptography;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Sign-in, MFA, token refresh, sign-out and password reset. MFA codes and reset tokens are mailed through
/// <see cref="IEmailSender"/> and stored hashed on the user with an expiry; only the hash ever touches the database.
/// </summary>
public static class AuthEndpoints
{
    private const int MinPasswordLength = 8;
    /// <summary>Sliding-window limit per client address on the endpoints that take a password, a code or a token.</summary>
    public const string RateLimitPolicy = "auth";

    public static IEndpointRouteBuilder MapAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/auth").WithTags("Auth").AllowAnonymous();

        g.MapPost("login", LoginAsync).RequireRateLimiting(RateLimitPolicy)
            .WithSummary("Sign in with e-mail or employee number + password. Administrators get an MFA challenge and a code by e-mail. 423 with Retry-After while the account is locked after repeated wrong passwords.");
        g.MapPost("mfa", MfaAsync).RequireRateLimiting(RateLimitPolicy).WithSummary("Complete the MFA challenge with the 6-digit code that was e-mailed.");
        g.MapPost("refresh", RefreshAsync).WithSummary("Rotate the refresh token and get a new access token.");
        g.MapPost("logout", LogoutAsync).WithSummary("Revoke the refresh token.");
        g.MapPost("forgot-password", ForgotPasswordAsync).RequireRateLimiting(RateLimitPolicy).WithSummary("Always 200: no account enumeration. Mails a time-limited reset link to a known, active address.");
        g.MapPost("reset-password", ResetPasswordAsync).RequireRateLimiting(RateLimitPolicy).WithSummary("Consume the reset token and set a new password; every refresh token of the account is revoked.");
        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, AppDbContext db, TokenService tokens, IPasswordHasher<AppUser> hasher, EmailOutbox outbox, IOptions<AuthOptions> auth,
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

        var now0 = clock.GetUtcNow();
        if (user?.LockedUntil is { } lockedUntil && lockedUntil > now0)
        {
            await audit.RecordAsync(AuditLog.LoginFailed, user.Id, new { user = id, reason = "Locked", until = lockedUntil, device = request.Device }, ct: ct);
            var retry = Math.Max(1, (int)Math.Ceiling((lockedUntil - now0).TotalSeconds));
            return Results.Problem(title: "Account locked", detail: $"Too many wrong passwords. Try again in {Math.Max(1, retry / 60)} minute(s) or ask the administrator to reset the password.",
                statusCode: StatusCodes.Status423Locked, extensions: new Dictionary<string, object?> { ["retryAfterSeconds"] = retry, ["locked"] = true });
        }
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password) == PasswordVerificationResult.Failed)
        {
            log.LogInformation("Failed sign-in for {User}", id);
            var lockedNow = false;
            if (user is not null)
            {
                user.FailedLoginAttempts++;
                if (user.FailedLoginAttempts >= Math.Max(1, auth.Value.LockoutAttempts))
                {
                    user.LockedUntil = now0.AddMinutes(Math.Max(1, auth.Value.LockoutMinutes));
                    user.FailedLoginAttempts = 0;
                    lockedNow = true;
                }
                await db.SaveChangesAsync(ct);
            }
            await audit.RecordAsync(AuditLog.LoginFailed, user?.Id, new { user = id, reason = "InvalidCredentials", attempts = user?.FailedLoginAttempts, device = request.Device }, ct: ct);
            if (lockedNow) await audit.RecordAsync(AuditLog.AccountLocked, user!.Id, new { until = user.LockedUntil, device = request.Device }, ct: ct);
            // Same answer whether the account exists, the password was wrong or the last attempt just locked it.
            return Results.Problem(title: "Invalid credentials", statusCode: StatusCodes.Status401Unauthorized);
        }
        if (user.FailedLoginAttempts > 0 || user.LockedUntil is not null) { user.FailedLoginAttempts = 0; user.LockedUntil = null; }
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
            var now = clock.GetUtcNow();
            var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
            user.MfaCodeHash = TokenService.Hash(code);
            user.MfaCodeExpiresAt = now.AddMinutes(Math.Max(1, auth.Value.MfaCodeMinutes));
            user.MfaAttempts = 0;
            await db.SaveChangesAsync(ct);
            // Through the outbox (Setup › Email log): tried now, retried by the dispatcher while the code is still valid.
            var sent = await outbox.EnqueueAndSendNowAsync(new EmailMessage([user.Email], "Your CPC Accommodation sign-in code",
                    $"Hello {user.FullName},\n\nYour sign-in code is {code}. It is valid for {auth.Value.MfaCodeMinutes} minutes and works once.\n\nIf you did not try to sign in, change your password and tell the administrator."),
                EmailOutboxMessage.KindAuth, user.Id, ct);
            if (!sent)
            {
                log.LogError("Could not e-mail the MFA code to user {UserId}; the message stays queued", user.Id);
                if (!auth.Value.MfaAcceptAnyCode)
                    return Results.Problem(title: "Could not send the sign-in code", detail: "E-mail delivery failed; ask the administrator to check the mail settings.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            await audit.RecordAsync(AuditLog.MfaChallenged, user.Id, new { device = request.Device }, actor: user, ct: ct);
            return Results.Ok(new LoginResponse(true, tokens.CreateMfaToken(user.Id), null, null, null));
        }

        user.LastLoginAt = clock.GetUtcNow();
        var response = await tokens.IssueAsync(TokenService.BuildAccess(user), request.Device, ct);
        await audit.RecordAsync(AuditLog.Login, user.Id, new { device = request.Device, mfa = false }, actor: user, ct: ct);
        return Results.Ok(response);
    }

    private static async Task<IResult> MfaAsync(MfaRequest request, TokenService tokens, AppDbContext db, IOptions<AuthOptions> auth, TimeProvider clock, AuditLog audit, CancellationToken ct)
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
        var user = access.User;
        if (!user.IsActive)
        {
            await audit.RecordAsync(AuditLog.LoginFailed, user.Id, new { reason = "Suspended", mfa = true }, ct: ct);
            return Results.Problem(title: "Account suspended", statusCode: StatusCodes.Status423Locked);
        }

        var now = clock.GetUtcNow();
        if (!auth.Value.MfaAcceptAnyCode)
        {
            if (user.MfaCodeHash is null || user.MfaCodeExpiresAt is null || user.MfaCodeExpiresAt < now)
            {
                await audit.RecordAsync(AuditLog.MfaFailed, user.Id, new { reason = "CodeExpired" }, ct: ct);
                return Results.Problem(title: "Code expired", detail: "Sign in again to receive a new code.", statusCode: StatusCodes.Status401Unauthorized);
            }
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(user.MfaCodeHash), Convert.FromHexString(TokenService.Hash(request.Code))))
            {
                user.MfaAttempts++;
                var locked = user.MfaAttempts >= Math.Max(1, auth.Value.MfaMaxAttempts);
                if (locked) { user.MfaCodeHash = null; user.MfaCodeExpiresAt = null; }
                await db.SaveChangesAsync(ct);
                await audit.RecordAsync(AuditLog.MfaFailed, user.Id, new { reason = locked ? "TooManyAttempts" : "WrongCode", attempts = user.MfaAttempts }, ct: ct);
                return Results.Problem(title: locked ? "Too many attempts" : "Invalid code", detail: locked ? "Sign in again to receive a new code." : null, statusCode: StatusCodes.Status401Unauthorized);
            }
        }
        user.MfaCodeHash = null; user.MfaCodeExpiresAt = null; user.MfaAttempts = 0;
        user.LastLoginAt = now;
        var response = await tokens.IssueAsync(access, null, ct);
        await audit.RecordAsync(AuditLog.Login, user.Id, new { mfa = true }, actor: user, ct: ct);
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

    /// <summary>Always 200 so the address book cannot be probed; a known active address gets a one-hour reset link.</summary>
    private static async Task<IResult> ForgotPasswordAsync(ForgotPasswordRequest request, AppDbContext db, EmailOutbox outbox, IOptions<AuthOptions> auth,
        IOptions<NotificationOptions> notifications, TimeProvider clock, AuditLog audit, ILogger<TokenService> log, CancellationToken ct)
    {
        var email = request.Email?.Trim() ?? "";
        if (email.Length == 0) return Results.Ok();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email && u.IsActive, ct);
        if (user is null) { log.LogInformation("Password reset requested for an unknown or inactive address"); return Results.Ok(); }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        user.PasswordResetTokenHash = TokenService.Hash(token);
        user.PasswordResetExpiresAt = clock.GetUtcNow().AddMinutes(Math.Max(5, auth.Value.PasswordResetMinutes));
        await db.SaveChangesAsync(ct);

        var baseUrl = notifications.Value.WebBaseUrl?.TrimEnd('/');
        var link = $"{baseUrl}/reset-password?token={Uri.EscapeDataString(token)}";
        var sent = await outbox.EnqueueAndSendNowAsync(new EmailMessage([user.Email], "Reset your CPC Accommodation password",
                $"Hello {user.FullName},\n\nOpen this link to choose a new password (valid for {auth.Value.PasswordResetMinutes} minutes, usable once):\n{link}\n\nIf you did not ask for this, ignore the message; your password stays as it is."),
            EmailOutboxMessage.KindAuth, user.Id, ct);
        if (!sent) log.LogError("Could not e-mail the password reset link to user {UserId}; the message stays queued", user.Id);
        await audit.RecordAsync(AuditLog.PasswordResetRequested, user.Id, null, actor: user, ct: ct);
        return Results.Ok();
    }

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest request, AppDbContext db, IPasswordHasher<AppUser> hasher, TimeProvider clock, AuditLog audit, NotificationService notifications, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token)) throw ApiProblemException.Validation(nameof(request.Token), "Token is required.");
        if (request.NewPassword is null || request.NewPassword.Length < MinPasswordLength)
            throw ApiProblemException.Validation(nameof(request.NewPassword), $"The password must be at least {MinPasswordLength} characters.");
        if (!request.NewPassword.Any(char.IsLetter) || !request.NewPassword.Any(char.IsDigit))
            throw ApiProblemException.Validation(nameof(request.NewPassword), "The password must contain letters and digits.");

        var hash = TokenService.Hash(request.Token.Trim());
        var now = clock.GetUtcNow();
        var user = await db.Users.Include(u => u.RefreshTokens).FirstOrDefaultAsync(u => u.PasswordResetTokenHash == hash, ct);
        if (user is null || user.PasswordResetExpiresAt is null || user.PasswordResetExpiresAt < now || !user.IsActive)
        {
            await audit.RecordAsync(AuditLog.PasswordResetFailed, user?.Id, new { reason = user is null ? "UnknownToken" : "Expired" }, ct: ct);
            return Results.Problem(title: "Reset link invalid or expired", detail: "Request a new link from the sign-in page.", statusCode: StatusCodes.Status400BadRequest);
        }

        user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
        user.PasswordResetTokenHash = null;
        user.PasswordResetExpiresAt = null;
        user.MfaCodeHash = null; user.MfaCodeExpiresAt = null; user.MfaAttempts = 0;
        user.FailedLoginAttempts = 0; user.LockedUntil = null;
        foreach (var t in user.RefreshTokens.Where(t => t.RevokedAt is null)) t.RevokedAt = now;
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(AuditLog.PasswordReset, user.Id, new { refreshTokensRevoked = user.RefreshTokens.Count(t => t.RevokedAt == now) }, actor: user, ct: ct);
        await notifications.PasswordChangedAsync(user, user.FullName, ct);
        return Results.NoContent();
    }
}
