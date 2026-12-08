namespace Accommodation.Api.Auth;

/// <summary>Sign-in policy knobs: the e-mailed MFA code and the password-reset token.</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>
    /// Development convenience only: any 6-digit code completes the MFA step (the real code is still generated and
    /// mailed to the pickup directory). The API logs a warning when this is on outside Development.
    /// </summary>
    public bool MfaAcceptAnyCode { get; set; }
    public int MfaCodeMinutes { get; set; } = 10;
    public int MfaMaxAttempts { get; set; } = 5;
    public int PasswordResetMinutes { get; set; } = 60;
    /// <summary>Wrong passwords before the account locks, and for how long. A successful sign-in or an administrator password reset clears the count.</summary>
    public int LockoutAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    /// <summary>Sign-in, MFA, forgot-password and reset-password requests allowed per client address per minute.</summary>
    public int RequestsPerMinute { get; set; } = 20;
}
