namespace Accommodation.Contracts.Auth;

public sealed record LoginRequest(string User, string Password, string? Device);

public sealed record MfaRequest(string MfaToken, string Code);

public sealed record RefreshRequest(string RefreshToken);

public sealed record LogoutRequest(string? RefreshToken);

public sealed record ForgotPasswordRequest(string Email);

/// <summary>
/// Either a completed sign-in (tokens present) or an MFA challenge (MfaRequired = true, MfaToken present).
/// </summary>
public sealed record LoginResponse(
    bool MfaRequired,
    string? MfaToken,
    string? AccessToken,
    string? RefreshToken,
    DateTimeOffset? ExpiresAt);

public sealed record UserProfileDto(
    string Id,
    string Name,
    string? Email,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> Buildings,
    bool CanViewSensitive);

/// <summary>Consumes the token from the reset mail; the password rules are the same as for administrators setting one.</summary>
public sealed record ResetPasswordRequest(string Token, string NewPassword);
